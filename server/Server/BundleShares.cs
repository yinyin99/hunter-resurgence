// The price of a bundle's copies (#1729, docs/server.md#selling-back): each copy of a bundle bought here is tied in `purchases` to its share of the price paid, so it sells back like a single purchase,
// and `admin backfill-bundle-shares` writes the shares of the bundles bought before that.
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>What each of the delivered copies cost: <paramref name="price"/> split in proportion to the item's own list price in the currency (<see cref="Listed"/>: the catalogue's `silver_price` for gm$, `price` for em$,
    /// the derived 17 x em$ when an item has no gm$ price of its own), each share rounded down and the remainder paid to nobody, so the shares add up to at most the price paid. The same rule for one item bought n times
    /// (equal weights: price / n). Nothing to split by (no listed price): 0 each.</summary>
    long[] Shares(IReadOnlyList<long> ids, string currency, long price)
    {
        var key = currency == "gm" ? "silver_price" : "price";
        long[] weight = [.. ids.Select(i => Listed(items[i], key))];
        var sum = weight.Sum();
        return [.. weight.Select(w => sum == 0 ? 0 : price * w / sum)];
    }

    /// <summary>One bundle payment of an account and the copies it delivered that still have no `purchases` row: <see cref="Shares"/> of the amount paid, per copy in delivery order.</summary>
    sealed record BundleCopies(long Payment, long Ts, string Currency, long Paid, long[] Guids, long[] ItemIds, long[] Shares);

    /// <summary>The bundle payments of an account whose copies <see cref="BackfillBundleShares"/> can tie to their share without doubt, and how many payments it leaves: those with no copy to tie (sold, used up, or already done) and those with more than one way to read them.
    /// A payment is a bundle's when its wallet row `In-game payment.` lists at least two different items (a purchase of one item buys that item alone), all in the catalogue, that a catalogue bundle lists too (at least that many of
    /// each) for no more than the bundle's list price in the currency (a sale or an owned share only lowers it). The copies are the account's rows with no `purchases` row at consecutive guids (a delivery takes the next guid for each
    /// item in order) holding the payment's items in the payment's order. Payments of the same items must be paid the same amount unless there is exactly one run of copies for each (then the oldest payment is the lowest guids); more
    /// runs than payments, runs that overlap each other or another payment's, or no run at all leave the payment.</summary>
    (List<BundleCopies> Found, int NoCopies, int Doubtful) BundleCopiesOf(Db con)
    {
        SortedDictionary<long, long> held = new(con.Rows("SELECT guid, item_id FROM items WHERE account_id = $a AND guid NOT IN (SELECT guid FROM purchases WHERE account_id = $a)").ToDictionary(r => (long)r[0], r => (long)r[1]));
        var payments = new List<(long N, long Ts, string Currency, long Paid, long[] Ids)>();
        foreach (var r in con.Rows("SELECT n, ts, currency, amount, item_ids FROM wallet_log WHERE account_id = $a AND summary = ? AND amount < 0 ORDER BY n", PAYMENT))
        {
            var (currency, amount) = ((string)r[2], Convert.ToDouble(r[3]));
            if (currency is not ("em" or "gm") || amount != Math.Floor(amount) || JsonNode.Parse((string)r[4]) is not JsonArray a) continue;
            long[] ids = [.. a.Select(Py.L)];
            if (ids.Distinct().Count() < 2 || !ids.All(items.ContainsKey) || !ListedByABundle(ids, currency, (long)-amount)) continue;
            payments.Add(((long)r[0], (long)r[1], currency, (long)-amount, ids));
        }
        var groups = payments.GroupBy(p => string.Join(',', p.Ids)).Select(g => (List: g.ToList(), Starts: held.Keys.Where(s => Matches(held, s, g.First().Ids)).ToList())).ToList();
        var claims = groups.SelectMany(g => g.Starts.SelectMany(s => Enumerable.Range(0, g.List[0].Ids.Length).Select(j => s + j))).GroupBy(x => x).ToDictionary(x => x.Key, x => x.Count());
        var (found, none, doubt) = (new List<BundleCopies>(), 0, 0);
        foreach (var (list, starts) in groups)
        {
            var k = list[0].Ids.Length;
            if (starts.Count == 0) { none += list.Count; continue; }
            if (starts.Count > list.Count || starts.Any(s => Enumerable.Range(0, k).Any(j => claims[s + j] > 1))
                || starts.Count < list.Count && list.Any(p => (p.Currency, p.Paid) != (list[0].Currency, list[0].Paid))) { doubt += list.Count; continue; }
            for (var i = 0; i < starts.Count; i++)
            {
                var p = starts.Count == list.Count ? list[i] : list[0];
                found.Add(new(p.N, p.Ts, p.Currency, p.Paid, [.. Enumerable.Range(0, k).Select(j => starts[i] + j)], p.Ids, Shares(p.Ids, p.Currency, p.Paid)));
            }
            none += list.Count - starts.Count;
        }
        return ([.. found.OrderBy(f => f.Guids[0])], none, doubt);
    }

    static bool Matches(SortedDictionary<long, long> held, long start, long[] ids) => ids.Select((id, j) => held.TryGetValue(start + j, out var h) && h == id).All(x => x);

    /// <summary>Whether a catalogue bundle lists every item of <paramref name="ids"/> at least as often, at a list price in the currency of at least <paramref name="paid"/>.</summary>
    bool ListedByABundle(long[] ids, string currency, long paid) =>
        Arr(G(application, "bundles", null)).Any(b => b is not null && Arr(b["items"]).Select(x => Py.L(x)).ToArray() is var listed
            && ids.GroupBy(i => i).All(g => listed.Count(x => x == g.Key) >= g.Count()) && (currency == "gm" ? BundleGmList(b) : Whole(b["price"])) >= paid);

    /// <summary>`admin backfill-bundle-shares` (#1729): the copies of a bundle bought before each copy had a price (a bundle's payment is in the wallet history, <see cref="BundleCopiesOf"/>) get their `purchases` row, at their share of the amount paid, so they sell back.
    /// One JSON line per payment {account, payment, currency, paid, copies: [{guid, item, name, share}]} in account and guid order, then a total line {accounts, payments, copies, em, gm (the shares), noCopies and doubtful (payments left, see <see cref="BundleCopiesOf"/>), applied}. With
    /// <paramref name="apply"/> each account is one transaction that judges again inside it; without it nothing is written and no write lock is taken. A second run lists nothing.</summary>
    public List<string> BackfillBundleShares(bool apply, long? only = null)
    {
        var lines = new List<string>();
        long accounts = 0, payments = 0, copies = 0, em = 0, gm = 0, none = 0, doubt = 0;
        foreach (var account in only is { } one ? [one] : Store.AccountIds().Order().ToList())
        {
            using var con = Con(account);
            con.Begin(apply);
            var (found, noCopies, doubtful) = BundleCopiesOf(con);
            (none, doubt) = (none + noCopies, doubt + doubtful);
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
        lines.Add(new JsonObject { ["accounts"] = accounts, ["payments"] = payments, ["copies"] = copies, ["em"] = em, ["gm"] = gm, ["noCopies"] = none, ["doubtful"] = doubt, ["applied"] = apply }.ToJsonString(LineJson));
        return lines;
    }
}
