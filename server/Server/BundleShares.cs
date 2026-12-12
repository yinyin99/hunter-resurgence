// The price of a bundle's copies (#1729, docs/server.md#selling-back): each copy of a bundle bought here is tied in `purchases` to its share of the price paid, so it sells back like a single purchase,
// and `admin backfill-bundle-shares` writes the shares of the bundles bought before that.
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>What each of the delivered copies cost: <paramref name="price"/> split in proportion to the item's own list price in the currency (<see cref="Listed"/>: the catalogue's `silver_price` for gm$, `price` for em$,
    /// the derived 17 x em$ when an item has no gm$ price of its own), each share rounded down and the remainder paid to nobody. A price below 0 counts as none (an item with no weight has no share), so the shares add up to
    /// at most the price paid. The same rule for one item bought n times (equal weights: price / n). Nothing to split by (no weight): 0 each.</summary>
    long[] Shares(IReadOnlyList<long> ids, string currency, long price)
    {
        var key = currency == "gm" ? "silver_price" : "price";
        long[] weight = [.. ids.Select(i => Math.Max(0, Listed(items[i], key)))];
        var sum = weight.Sum();
        return [.. weight.Select(w => sum == 0 ? 0 : price * w / sum)];
    }

    /// <summary>One bundle payment of an account and the copies it delivered that still have no `purchases` row: <see cref="Shares"/> of the amount paid, per copy in delivery order.</summary>
    sealed record BundleCopies(long Payment, long Ts, string Currency, long Paid, long[] Guids, long[] ItemIds, long[] Shares);

    /// <summary>A copy of the account that has a `purchases` row: when and in what it was paid, or <c>Restored</c> 1.</summary>
    sealed record Rowed(long Item, long Ts, string Currency, long Restored);

    /// <summary>What <see cref="BundleCopiesOf"/> found for an account: the copies to tie, and the payments it leaves, counted by why: <c>Done</c> (their copies have their rows already), <c>NoCopies</c> (no run of copies is left) and
    /// <c>Doubtful</c> (a run could belong to another delivery, or the history cannot tell).</summary>
    sealed record BundlePlan(List<BundleCopies> Found, int Done, int NoCopies, int Doubtful);

    /// <summary>The bundle payments of an account whose copies <see cref="BackfillBundleShares"/> ties to their share, and what it leaves. Only payments from before <paramref name="since"/> (when the server first started with the rule: a later
    /// purchase wrote its rows itself) and after the account's latest restore that replaced its profile (what such a restore leaves is not what the payment delivered) are read. A payment is a bundle's when its wallet row `In-game payment.`
    /// lists at least two different items (a purchase of one item buys that item alone), all in the catalogue, that a catalogue bundle lists too (at least as often) for no more than the bundle's list price in the currency (a sale or an owned share
    /// only lowers it). Its copies are the account's rows with no `purchases` row at consecutive guids (a delivery takes the next guid for each item in order) holding the payment's items in the payment's order. The wallet names the items, not the
    /// guids, so a run only counts when nothing else could own it: (1) a payment whose run already has rows with the payment's own time and currency is done, not read again; (2) the runs and the deliveries of the same items must be equal in number:
    /// the payments and the other wallet rows that list those items (a referral, bounty or daily reward) taken in order of the wallet's `n` against the runs in order of the guid; payments only of the same amount may outnumber the runs
    /// (copies gone), more runs than deliveries leave the payments (a grant, a mission reward); (3) a run must lie between the copies the account bought here before the payment and the ones it bought after (their `purchases` times, guids
    /// that do not grow with time leave the payment); (4) runs that overlap each other leave their payments.</summary>
    BundlePlan BundleCopiesOf(Db con, long since)
    {
        SortedDictionary<long, long> held = [];
        Dictionary<long, Rowed> rowed = [];
        foreach (var r in con.Rows("SELECT i.guid, i.item_id, p.guid, p.ts, p.currency, p.restored FROM items i LEFT JOIN purchases p ON p.account_id = $a AND p.guid = i.guid WHERE i.account_id = $a"))
            if (r[2] is DBNull) held[(long)r[0]] = (long)r[1];
            else rowed[(long)r[0]] = new((long)r[1], (long)r[3], (string)r[4], (long)r[5]);
        var restoredAt = con.Scalar("SELECT MAX(ts) FROM restore_audit WHERE account_id = $a AND report LIKE ?", "%account: profile replaced%") is long at ? at : 0;
        var (done, doubt) = (0, 0);
        var payments = new List<(long N, long Ts, string Currency, long Paid, long[] Ids)>();
        var others = new List<(long N, long[] Ids)>();  // the other wallet rows that deliver items: a reward is one more delivery of the same items
        foreach (var r in con.Rows("SELECT n, ts, currency, amount, summary, item_ids FROM wallet_log WHERE account_id = $a AND item_ids <> '[]' AND summary NOT LIKE ? ORDER BY n", SOLD + "%"))
        {
            if (JsonNode.Parse((string)r[5]) is not JsonArray a) continue;
            long[] ids = [.. a.Select(Py.L)];
            if ((string)r[4] != PAYMENT) { others.Add(((long)r[0], ids)); continue; }
            var (currency, amount) = ((string)r[2], Convert.ToDouble(r[3]));
            if (amount >= 0 || currency is not ("em" or "gm") || amount != Math.Floor(amount) || ids.Distinct().Count() < 2 || !ids.All(items.ContainsKey) || !ListedByABundle(ids, currency, (long)-amount)
                || (long)r[1] >= since)
                continue;
            if ((long)r[1] <= restoredAt) { doubt++; continue; }
            if (Matches(rowed, ids, currency, (long)r[1])) { done++; continue; }
            payments.Add(((long)r[0], (long)r[1], currency, (long)-amount, ids));
        }
        var groups = payments.GroupBy(p => string.Join(',', p.Ids)).Select(g => (List: g.ToList(), Starts: held.Keys.Where(s => Matches(held, s, g.First().Ids)).ToList())).ToList();
        var claims = groups.SelectMany(g => g.Starts.SelectMany(s => Enumerable.Range(0, g.List[0].Ids.Length).Select(j => s + j))).GroupBy(x => x).ToDictionary(x => x.Key, x => x.Count());
        var anchors = rowed.Where(r => r.Value.Restored == 0).Select(r => (Guid: r.Key, r.Value.Ts)).ToList();
        var (found, none) = (new List<BundleCopies>(), 0);
        foreach (var (list, starts) in groups)
        {
            var ids = list[0].Ids;
            var k = ids.Length;
            if (starts.Count == 0) { none += list.Count; continue; }
            var rewards = others.Count(o => ids.GroupBy(i => i).All(g => o.Ids.Count(x => x == g.Key) >= g.Count()));
            var equalPaid = list.All(p => (p.Currency, p.Paid) == (list[0].Currency, list[0].Paid));
            if (starts.Any(s => Enumerable.Range(0, k).Any(j => claims[s + j] > 1))
                || (rewards > 0 ? starts.Count != list.Count + rewards : starts.Count > list.Count || starts.Count < list.Count && !equalPaid)
                || !starts.All(s => list.Any(p => Between(anchors, p.Ts, s, k))))
            {
                doubt += list.Count;
                continue;
            }
            // the deliveries in the order of the wallet, the runs in the order of the guids; a reward's run is left alone
            var order = list.Select(p => (p.N, Pay: (long?)p.N)).Concat(others.Where(o => ids.GroupBy(i => i).All(g => o.Ids.Count(x => x == g.Key) >= g.Count())).Select(o => (o.N, Pay: (long?)null))).OrderBy(d => d.N).ToList();
            var taken = new List<(long Start, long Payment)>();
            if (rewards > 0) { for (var i = 0; i < starts.Count; i++) if (order[i].Pay is { } n) taken.Add((starts[i], n)); }
            else for (var i = 0; i < starts.Count; i++) taken.Add((starts[i], starts.Count == list.Count ? list[i].N : list[0].N));
            if (taken.Any(t => !Between(anchors, list.First(p => p.N == t.Payment).Ts, t.Start, k)))
            {
                doubt += list.Count;
                continue;
            }
            foreach (var (start, payment) in taken)
            {
                var p = list.First(x => x.N == payment);
                found.Add(new(p.N, p.Ts, p.Currency, p.Paid, [.. Enumerable.Range(0, k).Select(j => start + j)], p.Ids, Shares(p.Ids, p.Currency, p.Paid)));
            }
            none += list.Count - taken.Count;
        }
        return new([.. found.OrderBy(f => f.Guids[0])], done, none, doubt);
    }

    static bool Matches(SortedDictionary<long, long> held, long start, long[] ids) => ids.Select((id, j) => held.TryGetValue(start + j, out var h) && h == id).All(x => x);

    /// <summary>Whether the copies from <paramref name="start"/> up are the payment's own and already have their rows: the payment's items in order, `restored` 0, its currency and its time.</summary>
    static bool Matches(Dictionary<long, Rowed> rowed, long[] ids, string currency, long ts) =>
        rowed.Keys.Any(s => ids.Select((id, j) => rowed.TryGetValue(s + j, out var r) && (r.Item, r.Restored, r.Currency, r.Ts) == (id, 0L, currency, ts)).All(x => x));

    /// <summary>Whether the run of <paramref name="k"/> copies from <paramref name="start"/> lies where a delivery at <paramref name="ts"/> can be: above the guid of every copy the account bought here earlier and below that of every one
    /// bought later (<paramref name="anchors"/>: guid and purchase time). Guids that do not grow with time (a guid taken again, a copy given back) leave no place.</summary>
    static bool Between(List<(long Guid, long Ts)> anchors, long ts, long start, int k)
    {
        var lo = anchors.Where(a => a.Ts < ts).Select(a => a.Guid).DefaultIfEmpty(0).Max();
        var hi = anchors.Where(a => a.Ts > ts).Select(a => a.Guid).DefaultIfEmpty(long.MaxValue).Min();
        return lo < hi && start > lo && start + k - 1 < hi;
    }

    /// <summary>Whether a catalogue bundle lists every item of <paramref name="ids"/> at least as often, at a list price in the currency of at least <paramref name="paid"/>.</summary>
    bool ListedByABundle(long[] ids, string currency, long paid) =>
        Arr(G(application, "bundles", null)).Any(b => b is not null && Arr(b["items"]).Select(x => Py.L(x)).ToArray() is var listed
            && ids.GroupBy(i => i).All(g => listed.Count(x => x == g.Key) >= g.Count()) && (currency == "gm" ? BundleGmList(b) : Whole(b["price"])) >= paid);

    /// <summary>`admin backfill-bundle-shares` (#1729): the copies of a bundle bought before each copy had a price (a bundle's payment is in the wallet history, <see cref="BundleCopiesOf"/>) get their `purchases` row, at their share of the amount paid, so they sell back.
    /// One JSON line per payment {account, payment, currency, paid, copies: [{guid, item, name, share}]} in account and guid order, then a total line {accounts, payments, copies, em, gm (the shares), noCopies and doubtful (payments left, see <see cref="BundleCopiesOf"/>), applied}. With
    /// <paramref name="apply"/> each account is one transaction that judges again inside it; without it nothing is written and no write lock is taken. A second run lists nothing.</summary>
    public List<string> BackfillBundleShares(bool apply, long? only = null)
    {
        long since;
        using (var shared = Store.Open())
            since = shared.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name = 'bundle_shares'") is 1L && shared.Scalar("SELECT since FROM bundle_shares") is long t
                ? t : throw new InvalidOperationException("the database has no bundle_shares mark: start the server of this version once");
        var lines = new List<string>();
        long accounts = 0, payments = 0, copies = 0, em = 0, gm = 0, none = 0, doubt = 0, done = 0;
        foreach (var account in only is { } one ? [one] : Store.AccountIds().Order().ToList())
        {
            using var con = Con(account);
            con.Begin(apply);
            var plan = BundleCopiesOf(con, since);
            (none, doubt, done) = (none + plan.NoCopies, doubt + plan.Doubtful, done + plan.Done);
            var found = plan.Found;
            if (found.Count > 0) accounts++;
            foreach (var f in found)
            {
                lines.Add(new JsonObject
                {
                    ["account"] = account, ["payment"] = f.Payment, ["currency"] = f.Currency, ["paid"] = f.Paid,
                    ["copies"] = new JsonArray([.. f.Guids.Select((g, j) => (JsonNode?)new JsonObject { ["guid"] = g, ["item"] = f.ItemIds[j], ["name"] = ItemName(f.ItemIds[j]), ["share"] = f.Shares[j] })]),
                }.ToJsonString(LineJson));
                (payments, copies) = (payments + 1, copies + f.Guids.Length);
                if (f.Currency == "gm") gm += f.Shares.Sum(); else em += f.Shares.Sum();
                if (apply)
                    for (var j = 0; j < f.Guids.Length; j++)
                        PlayerRows.MarkBought(con, f.Guids[j], f.ItemIds[j], f.Currency, f.Shares[j], f.Ts);
            }
            if (apply) con.Commit();
        }
        lines.Add(new JsonObject { ["accounts"] = accounts, ["payments"] = payments, ["copies"] = copies, ["em"] = em, ["gm"] = gm, ["done"] = done, ["noCopies"] = none, ["doubtful"] = doubt, ["applied"] = apply }.ToJsonString(LineJson));
        return lines;
    }
}
