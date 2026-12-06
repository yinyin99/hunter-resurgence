// What a restore keeps of the store purchases made here (#1473, docs/server.md#what-a-restore-keeps) and the repair of the restores made before it (`admin restore-repair`).
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>The summary of the wallet row that gives a price back after a restore: this text and the item's name.</summary>
    public const string REFUNDED = "Refunded after a restore: ";

    /// <summary>The lodge item a lodge row names (`lodge_type_id`: a number, or text holding one); null when it names none.</summary>
    internal static long? LodgeTypeOf(JsonNode? node) =>
        node?["lodge_type_id"] is { } t ? Py.IsNum(t) ? Py.L(t) : Py.IsStr(t) && long.TryParse((string)t!, out var n) ? n : null : null;

    /// <summary>One copy of an item the account bought in the store here (a `purchases` row that is not `restored`) and still holds, as it was stored.</summary>
    internal sealed record Bought(long Guid, long ItemId, string Metadata, object Units, string Currency, long Paid, long Ts);

    /// <summary>What a restore is about to wipe that was bought here: the copies, oldest first, and the rows of the lodges the server made (ids from <see cref="ServerLodgeBase"/>) when one of the copies is a lodge item.</summary>
    internal sealed record BoughtHere(List<Bought> Copies, List<(string Source, string Id, string Node)> Lodges);

    /// <summary>The copies the account bought here, or null when it has none. Read before <see cref="PlayerRows.ClearModel"/>, inside the restore's transaction.</summary>
    internal BoughtHere? BoughtBefore(Db con)
    {
        List<Bought> copies = [.. con.Rows("SELECT i.guid, i.item_id, i.metadata, i.units, p.currency, p.paid, p.ts FROM items i JOIN purchases p ON p.guid = i.guid AND p.item_id = i.item_id"
                                           + " WHERE i.account_id = $a AND p.account_id = $a AND p.restored = 0 ORDER BY i.guid")
            .Select(r => new Bought((long)r[0], (long)r[1], (string)r[2], r[3], (string)r[4], (long)r[5], (long)r[6]))];
        if (copies.Count == 0) return null;
        return new(copies, copies.Any(c => facts.LodgeOfItem(c.ItemId) is not null)
            ? [.. LodgeRows(con).Where(r => ExactId(r.Id) >= ServerLodgeBase).Select(r => (r.Source, r.Id, r.Node))] : []);
    }

    /// <summary>The lodge ids (ascending) of each lodge item, from the rows of <see cref="BoughtHere.Lodges"/>: the lodge of a copy is the one at its position among the account's lodges of that type (a lodge has no link to its item copy).</summary>
    static Dictionary<long, List<string>> LodgesOfType(BoughtHere held) =>
        held.Lodges.GroupBy(l => l.Id)
            .Select(g => (Id: g.Key, Type: g.OrderByDescending(l => l.Source == LodgeList).Select(l => LodgeTypeOf(JsonNode.Parse(l.Node))).FirstOrDefault(t => t is not null)))
            .Where(l => l.Type is not null).OrderBy(l => ExactId(l.Id)).GroupBy(l => l.Type!.Value).ToDictionary(g => g.Key, g => g.Select(l => l.Id).ToList());

    /// <summary>The copies bought here are put back next to the restored items, inside the restore's transaction, after the restored items and the wallet are written (<see cref="Restorer"/>). Oldest first, a copy is kept (slot 0, a
    /// stack's units as they were, a new guid) unless it would put the account over its item's limit (<see cref="OverOwnLimit"/>), or is a lodge item of a type the restore brings a lodge of (<paramref name="restoredLodgeTypes"/>): its price is
    /// then paid back in the currency paid (a wallet row naming the item). A kept lodge item keeps its lodge, both rows under the id they had; a refunded one's lodge goes with it, its id is retired (`restore_keep`) and the trophies mounted in it
    /// are the account's again, unmounted (a harvest made here is a trophy by its own row, the lodge's slots were all that held it). A restored lodge is never touched.</summary>
    internal void KeepBought(Db con, BoughtHere held, IEnumerable<long?> restoredLodgeTypes, List<string> lines)
    {
        var restored = restoredLodgeTypes.OfType<long>().ToHashSet();
        var lodges = LodgesOfType(held);
        var (kept, refunded, em, gm) = (0, 0, 0L, 0L);
        foreach (var g in held.Copies.GroupBy(c => c.ItemId).OrderBy(g => g.Key))
        {
            var (lodge, ids, at) = (facts.LodgeOfItem(g.Key) is not null, lodges.GetValueOrDefault(g.Key) ?? [], 0);
            foreach (var c in g)
            {
                var lodgeId = at < ids.Count ? ids[at] : null;
                at++;
                if (lodge && restored.Contains(c.ItemId) || OverOwnLimit(con, c.ItemId, 1))
                {
                    refunded++;
                    if (c.Paid > 0 && AddCurrency(con, c.Currency, c.Paid, REFUNDED + ItemName(c.ItemId), [c.ItemId]) is not null)
                        (em, gm) = c.Currency == "em" ? (em + c.Paid, gm) : (em, gm + c.Paid);
                    if (lodgeId is not null)
                        con.Exec("UPDATE restore_keep SET lodge_last = MAX(lodge_last, ?)", ExactId(lodgeId));  // retired: the counter never gives it again
                    continue;
                }
                kept++;
                var metadata = JsonNode.Parse(c.Metadata) as JsonObject ?? [];
                foreach (var key in new[] { POSITION, DIRECTION, RESERVE, CLONE })  // the restored placements win: a copy comes back to the lodge
                    metadata.Remove(key);
                var guid = NextId(con, "items", "guid");
                PlayerRows.AddItem(con, guid, c.ItemId, 0, c.Units as long?, metadata);
                PlayerRows.MarkBought(con, guid, c.ItemId, c.Currency, c.Paid, c.Ts);
                foreach (var l in held.Lodges.Where(l => l.Id == lodgeId))
                    PlayerRows.AddLodge(con, l.Source, l.Id, JsonNode.Parse(l.Node));
            }
        }
        lines.Add($"bought here, put back: {kept} kept, {refunded} refunded ({em} em, {gm} gm)");
    }

    /// <summary>One copy a repair found: the payment (`wallet_log.n`) and its time, the item, the currency and the price of this copy.</summary>
    sealed record Copy(long Payment, long Ts, long ItemId, string Currency, long Paid);

    /// <summary>What the repair does for one item of an account: the copies it gives back and the ones it refunds instead.</summary>
    sealed record Repair(long Item, List<Copy> Given, List<Copy> Refunded);

    /// <summary>The repair of one account, read in its connection (<see cref="RepairRestores"/>). The payments are the account's `wallet_log` rows `In-game payment.` before its latest restore that replaced the profile (`restore_audit`, `account: profile replaced`) made before this rule started (`restore_keep.since`: a later restore kept what was bought, so it lost nothing);
    /// a row that bought one item `n` times is `n` copies, each at the price of its share. A `Sold: ` row before that restore (a sale back) takes the oldest copy of its item away: a copy sold is not given back. A payment that lists more than one item
    /// is a bundle: it is not a purchase of the rule and is left (counted). An item with no catalogue entry, a service and what is counted or used up (ammunition, consumables, licenses and fuel: a copy used up leaves no trace) are left, counted too.
    /// A payment the repair handled before (`restore_repairs`) is not given again. The copies of an item are judged oldest first by the rules of <see cref="KeepBought"/>, against what the account holds now.</summary>
    (List<Repair> Plan, int Consumables, int Bundles) RepairPlan(Db con)
    {
        if (con.Scalar("SELECT MAX(ts) FROM restore_audit WHERE account_id = $a AND report LIKE ? AND ts < (SELECT since FROM restore_keep)", "%account: profile replaced%") is not long restoredAt) return ([], 0, 0);
        var handled = con.Rows("SELECT payment FROM restore_repairs WHERE account_id = $a").Select(r => (long)r[0]).ToHashSet();
        var pool = new SortedDictionary<long, List<Copy>>();
        var bundles = 0;
        foreach (var r in con.Rows("SELECT n, ts, currency, amount, summary, item_ids FROM wallet_log WHERE account_id = $a AND ts < ?1 AND ((summary = ?2 AND amount < 0) OR summary LIKE ?3) ORDER BY n", restoredAt, PAYMENT, SOLD + "%"))
        {
            List<long> ids = JsonNode.Parse((string)r[5]) is JsonArray a ? [.. a.Select(Py.L)] : [];
            if (((string)r[4]).StartsWith(SOLD, StringComparison.Ordinal))
            {
                if (ids is [var sold] && pool.TryGetValue(sold, out var oldest) && oldest.Count > 0) oldest.RemoveAt(0);
            }
            else if (ids.Distinct().Count() > 1) bundles++;
            else if (ids.Count > 0)
            {
                var copy = new Copy((long)r[0], (long)r[1], ids[0], (string)r[2], (long)(-Convert.ToDouble(r[3])) / ids.Count);
                if (!pool.TryGetValue(ids[0], out var held)) pool[ids[0]] = held = [];
                held.AddRange(Enumerable.Repeat(copy, ids.Count));
            }
        }
        var (plan, consumables) = (new List<Repair>(), 0);
        foreach (var (item, copies) in pool)
        {
            var open = copies.Where(c => !handled.Contains(c.Payment)).ToList();
            if (open.Count == 0 || ItemInfo(item) is null || item == MissionResetItem) continue;
            if (Unlimited(item) || Box(item) is not null)
            {
                consumables += open.Count;
                continue;
            }
            var lodge = facts.LodgeOfItem(item) is not null && LodgeTypeCounts(con).ContainsKey(item);  // the account has a lodge of that type: it wins
            Repair repair = new(item, [], []);
            foreach (var c in open)
                (lodge || OverOwnLimit(con, item, repair.Given.Count + 1) ? repair.Refunded : repair.Given).Add(c);
            plan.Add(repair);
        }
        return (plan, consumables, bundles);
    }

    /// <summary>`admin restore-repair` (#1473): the items an account bought here before a restore that replaced its profile and lost by it are given back (<see cref="RepairPlan"/>), for every account (or `only`), with
    /// the conflict rules of <see cref="KeepBought"/>: a copy over its item's limit, or a lodge of a type the account has, is refunded in the currency paid instead (a wallet row naming the item); a lodge item that is given
    /// back makes its lodge under a new id from the counter, never the old one. The gm$ the wallet floor gave is not taken back. One JSON line per account and item {account, item, name, count, given, refunded, refundEm, refundGm}, then a
    /// total line. With `apply` each account is one short transaction that judges again inside it and writes the copies (`purchases`, so they sell back and a later restore keeps them), the refunds and what it handled
    /// (`restore_repairs`); a second run lists nothing. Without `apply` nothing is written and no write lock is taken (#1199).</summary>
    public List<string> RepairRestores(bool apply, long? only = null)
    {
        var lines = new List<string>();
        long accounts = 0, given = 0, refunded = 0, em = 0, gm = 0, consumables = 0, bundles = 0;
        foreach (var account in only is { } one ? [one] : Store.AccountIds().Order().ToList())
        {
            using var con = Con(account);
            con.Begin(apply);
            var (plan, skippedConsumables, skippedBundles) = RepairPlan(con);
            (consumables, bundles) = (consumables + skippedConsumables, bundles + skippedBundles);
            foreach (var r in plan)
            {
                var (refundEm, refundGm) = (r.Refunded.Where(c => c.Currency == "em").Sum(c => c.Paid), r.Refunded.Where(c => c.Currency == "gm").Sum(c => c.Paid));
                lines.Add(new JsonObject
                {
                    ["account"] = account, ["item"] = r.Item, ["name"] = ItemName(r.Item), ["count"] = r.Given.Count + r.Refunded.Count, ["given"] = r.Given.Count, ["refunded"] = r.Refunded.Count,
                    ["refundEm"] = refundEm, ["refundGm"] = refundGm,
                }.ToJsonString(LineJson));
                (given, refunded, em, gm) = (given + r.Given.Count, refunded + r.Refunded.Count, em + refundEm, gm + refundGm);
                if (!apply) continue;
                var guids = r.Given.Count > 0 ? Give(con, Enumerable.Repeat(r.Item, r.Given.Count)) : [];
                for (var k = 0; k < r.Given.Count; k++)
                    PlayerRows.MarkBought(con, guids[k], r.Item, r.Given[k].Currency, r.Given[k].Paid, r.Given[k].Ts);
                foreach (var c in r.Refunded.Where(c => c.Paid > 0))
                    AddCurrency(con, c.Currency, c.Paid, REFUNDED + ItemName(r.Item), [r.Item]);
                foreach (var p in r.Given.Concat(r.Refunded).GroupBy(c => c.Payment))
                    con.Exec("INSERT OR REPLACE INTO restore_repairs (account_id, payment, ts, given, refund) VALUES ($a, ?, ?, ?, ?)",
                             p.Key, Store.Now(), r.Given.Count(c => c.Payment == p.Key), r.Refunded.Where(c => c.Payment == p.Key).Sum(c => c.Paid));
            }
            if (apply) con.Commit();
            if (plan.Count > 0) accounts++;
        }
        lines.Add(new JsonObject
        {
            ["accounts"] = accounts, ["given"] = given, ["refunded"] = refunded, ["refundEm"] = em, ["refundGm"] = gm,
            ["skippedConsumables"] = consumables, ["skippedBundles"] = bundles, ["applied"] = apply,
        }.ToJsonString(LineJson));
        return lines;
    }
}
