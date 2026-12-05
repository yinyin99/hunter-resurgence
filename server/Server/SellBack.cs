// Selling an unused item back to the store (#928, community server): `POST /account/sell` and the `sell` offer of each row of `GET /account/inventory`. docs/server.md#selling-back.
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>The summary of the wallet row of a sale: this text and the item's name.</summary>
    public const string SOLD = "Sold: ";

    /// <summary>The share of the price a sale pays back, in percent (rounded down).</summary>
    const long SellBackPercent = 40;

    /// <summary>What selling a copy pays: the item, the currency of the wallet (em, gm) and the amount.</summary>
    public sealed record SellBackOffer(long ItemId, string Currency, long Refund);

    /// <summary>The offer for one inventory copy, or null and why not (the reason key `POST /account/sell` answers: `unknown`, `hunting`, `equipped`, `placed`, `ammunition`, `consumable`,
    /// `license`, `lodge`, `service`, `start_kit`, `not_sold`, `no_proof`, `no_wallet`, `too_cheap`). Only a copy in the lodge (slot 0, not placed, on no weapon rack) that a purchase of this server (its price paid, in its currency) or a restore
    /// (the catalogue's gm$ price; a start item only beyond the kit's count, never an item the store does not sell for gm$) tied to it in `purchases` is sold; no time limit. Call inside the account's connection.</summary>
    (SellBackOffer? Offer, string Why) SellCheck(Db con, SellReads reads, long guid, long itemId, long slot, string metadata, object? units, bool hunting)
    {
        if (hunting) return (null, "hunting");
        if (slot != 0) return (null, "equipped");
        if (metadata.Contains(POSITION, StringComparison.Ordinal) || metadata.Contains(CLONE, StringComparison.Ordinal) || reads.OnRack(guid, itemId)) return (null, "placed");
        if (items.GetValueOrDefault(itemId) is not { } item) return (null, "not_sold");
        if (IsAmmo(itemId)) return (null, "ammunition");
        if (units is long || Box(itemId) is not null) return (null, "consumable");
        if (IsLicense(item) || metadata.Contains("\"expires\"", StringComparison.Ordinal)) return (null, "license");
        if (facts.LodgeOfItem(itemId) is not null) return (null, "lodge");
        if (itemId == LoadoutItem) return (null, "service");  // delivering it made a loadout row the player may have filled: selling the item would leave that unlockable state behind
        if (itemId == MissionResetItem) return (null, "service");  // it is not delivered any more; a copy from before, or a restore's, is inert and sells for nothing
        if (reads.Purchase(guid, itemId) is not { } p) return (null, "no_proof");
        var (currency, paid) = (p.Currency, p.Paid);
        if (p.Restored == 1)
        {
            // a start item sells only beyond the copies the kit gives: the player keeps the kit's count
            if (StartItems().Count(k => Py.L(k!["item_id"]) == itemId) is var kit and > 0
                && (long)con.Scalar("SELECT COUNT(*) FROM items WHERE account_id = $a AND item_id = ?", itemId)! <= kit) return (null, "start_kit");
            // only a catalogue gm$ price counts: the 17 x em$ one (Listed) is derived, and a restored copy was never paid for here
            if (Whole(G(item, "silver_price", null)) < 1 || !StoreSells(item, "silver_price")) return (null, "not_sold");
            paid = Whole(item["silver_price"]);
        }
        if (!reads.HasWallet(currency)) return (null, "no_wallet");
        var refund = paid * SellBackPercent / 100;
        return refund > 0 ? (new SellBackOffer(itemId, currency, refund), "") : (null, "too_cheap");
    }

    /// <summary>What <see cref="SellCheck"/> asks the database for every copy, read once per call: the account's rack weapons, purchases and wallet currencies (the inventory has a copy per row, thousands for a collector).
    /// A rack that names either the copy's guid or its item id keeps the copy: the repo cannot tell which number a slot's `weapon_id` is (the game writes it, and the tests only use small numbers), so a mounted weapon is never sold,
    /// and a refusal by the wrong reading costs the player a sale, not an item.</summary>
    sealed class SellReads(Db con)
    {
        HashSet<long>? racked;
        Dictionary<long, (long Item, string Currency, long Paid, long Restored)>? bought;
        HashSet<string>? wallets;

        public bool OnRack(long guid, long itemId)
        {
            // a number the way SQL compares: a whole real equals the integer; a text id equals nothing
            racked ??= [.. con.Rows("SELECT json_extract(w.value, '$.weapon_id') FROM lodges l, json_each(CASE WHEN json_valid(l.node) THEN l.node ELSE '{}' END, '$.weapon_slots') w WHERE l.account_id = $a")
                .Select(r => r[0]).Where(v => v is long || v is double d && d == Math.Floor(d)).Select(Convert.ToInt64)];
            return racked.Contains(guid) || racked.Contains(itemId);
        }

        public (string Currency, long Paid, long Restored)? Purchase(long guid, long itemId)
        {
            bought ??= con.Rows("SELECT guid, item_id, currency, paid, restored FROM purchases WHERE account_id = $a").ToDictionary(r => (long)r[0], r => ((long)r[1], (string)r[2], (long)r[3], (long)r[4]));
            return bought.TryGetValue(guid, out var p) && p.Item == itemId ? (p.Currency, p.Paid, p.Restored) : null;
        }

        public bool HasWallet(string currency) => (wallets ??= [.. con.Rows("SELECT currency FROM wallet WHERE account_id = $a").Select(r => (string)r[0])]).Contains(currency);
    }

    /// <summary>The website's and the launcher's sale (`POST /account/sell`): the copy <paramref name="guid"/> of the account's own inventory is removed and its refund paid, with the wallet row `Sold: <item>`;
    /// the running game gets the new balance with its next heartbeat and the inventory at its next connect. The offer and the new balance, or null and the reason key (<see cref="SellCheck"/>; `unknown` for a copy the account does not hold).</summary>
    public (SellBackOffer? Offer, JsonNode? Balance, string Why) WebSell(long account, long guid)
    {
        using var con = Con(account);
        con.Begin();
        if (con.Rows("SELECT item_id, slot, metadata, units FROM items WHERE account_id = $a AND guid = ?", guid).FirstOrDefault() is not { } r)
            return (null, null, "unknown");
        var (offer, why) = SellCheck(con, new SellReads(con), guid, (long)r[0], (long)r[1], (string)r[2], r[3], HuntAlive(con));
        if (offer is null)
            return (null, null, why);
        con.Exec("DELETE FROM items WHERE account_id = $a AND guid = ?", guid);
        con.Exec("DELETE FROM purchases WHERE account_id = $a AND guid = ?", guid);
        var balance = AddCurrency(con, offer.Currency, offer.Refund, SOLD + Py.Str(items[offer.ItemId]["name"]), [offer.ItemId]);
        if (balance is null)
            return (null, null, "no_wallet");
        con.Exec("INSERT INTO pending (account_id, body) VALUES ($a, ?)", Py.Dumps(new JsonObject { ["amount"] = C(balance), ["type"] = offer.Currency, ["update"] = 15 }));
        con.Commit();
        return (offer, balance, "");
    }
}
