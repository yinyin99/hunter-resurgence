using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>#1729: a bundle's copies are tied to their share of the price paid (the items' own prices, rounded down), so they sell back for 40 % of it like a single purchase; `admin backfill-bundle-shares` does it for the bundles bought before.
/// Fictional catalogue: bundle 31 = a rifle (100 em$), a scope (50), a cheap lamp (20 em$, no gm$ price of its own: 340 derived) and an ammunition (10); a sale takes 25 % off its gm$ price.</summary>
public class BundleSellBackTests : StateTestBase
{
    static readonly JsonObject Cfg = new(Replay.HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));

    const string Catalogue = """
        {"species": [], "reserves": [], "locations": [],
         "items": [
           {"id": 1, "name": "Test Rifle", "subcat": {"id": 0}, "price": 100, "silver_price": 1700, "hidden": 0, "ownMultiple": true, "ownLimit": 5, "inventory": {}, "fit": {}},
           {"id": 2, "name": "Test Scope", "subcat": {"id": 0}, "price": 50, "silver_price": 850, "hidden": 0, "ownMultiple": false, "inventory": {}, "fit": {}},
           {"id": 3, "name": "Test Lamp", "subcat": {"id": 0}, "price": 20, "hidden": 0, "ownMultiple": true, "ownLimit": 5, "inventory": {}, "fit": {}},
           {"id": 4, "name": "Test Bad Price", "subcat": {"id": 0}, "price": -50, "hidden": 0, "ownMultiple": true, "ownLimit": 5, "inventory": {}, "fit": {}},
           {"id": 8, "name": "Test Ammo", "cat": 3, "subcat": {"id": 0}, "price": 10, "silver_price": 170, "hidden": 0, "units": {"count": 10, "name": "rounds"}, "inventory": {}, "fit": {}}],
         "categories": [{"id": 1, "title": "Weapons", "subcategories": [{"id": 0, "title": "Rifles"}], "default": 0}],
         "bundles": [{"id": 31, "name": "Test Pack", "price": 100.0, "items": [1, 2, 3, 8]}, {"id": 32, "name": "Test Odd Pack", "price": 100.0, "items": [1, 4]}]}
        """;

    const string Sales = """[{"name": "Pack", "from": "2020-01-01T00:00:00Z", "until": "2100-01-01T00:00:00Z", "percent": 25, "currencies": ["gm"], "bundles": [31]}]""";

    public BundleSellBackTests() => state = Make(withSale: false);

    State Make(bool withSale)
    {
        var made = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, (JsonObject)JsonNode.Parse(Catalogue)!, LOCALE, TEXTURES, offline: false);
        if (withSale) made.LoadStoreSales((JsonArray)JsonNode.Parse(Sales)!);
        using var con = made.Store.Open(ME);
        State.AddCurrency(con, "gm", 5000, "test");
        return made;
    }

    List<(long Guid, long Item, string Currency, long Paid, long Restored)> Rows()
    {
        using var con = state.Store.Open(ME);
        return [.. con.Rows("SELECT guid, item_id, currency, paid, restored FROM purchases WHERE account_id = $a AND guid > 200 ORDER BY guid")
            .Select(r => ((long)r[0], (long)r[1], (string)r[2], (long)r[3], (long)r[4]))];
    }

    long[] BoughtBundle(bool gms)
    {
        var before = Rows().Count;
        Assert.NotNull(state.WebBuy(ME, 31, true, 1, gms));
        return [.. Rows().Skip(before).Select(r => r.Guid)];
    }

    [Fact]
    public void ABundleBoughtWithGmGivesEachCopyItsShareOfThePriceAndSellsBackFortyPercentOfIt()
    {
        BoughtBundle(true);
        // 1,700 gm$ over the items' gm$ prices 1700, 850, 340 (17 x 20, derived), 170: 944, 472, 188, 94 (rounded down; the remainder of 2 is nobody's)
        var rows = Rows();
        Assert.Equal([(1L, 944L), (2L, 472L), (3L, 188L), (8L, 94L)], rows.Select(r => (r.Item, r.Paid)));
        Assert.All(rows, r => Assert.Equal(("gm", 0L), (r.Currency, r.Restored)));
        Assert.True(rows.Sum(r => r.Paid) <= 1700);
        var (offer, _, why) = state.WebSell(ME, rows[0].Guid);
        Assert.Equal((new State.SellBackOffer(1, "gm", 377), ""), (offer, why));  // 40 % of 944
        Assert.Equal(75L, state.WebSell(ME, rows[2].Guid).Offer!.Refund);  // 40 % of 188
    }

    [Fact]
    public void ABundleBoughtWithEmSellsBackInEmAndAnAmmunitionInItIsStillRefused()
    {
        var guids = BoughtBundle(false);
        // 100 em$ over 100, 50, 20, 10: 55, 27, 11, 5
        Assert.Equal([55L, 27L, 11L, 5L], Rows().Select(r => r.Paid));
        Assert.All(Rows(), r => Assert.Equal("em", r.Currency));
        Assert.Equal(new State.SellBackOffer(1, "em", 22), state.WebSell(ME, guids[0]).Offer);
        Assert.Equal("ammunition", state.WebSell(ME, guids[3]).Why);  // its share is recorded but never paid
        Assert.Equal(4L, state.WebSell(ME, guids[2]).Offer!.Refund);  // 40 % of 11
    }

    [Fact]
    public void ABundleBoughtOnSaleRefundsFromTheSalePrice()
    {
        state = Make(withSale: true);
        BoughtBundle(true);
        // 25 % off 1,700 gm$: 1,275 over 1700, 850, 340, 170
        Assert.Equal([708L, 354L, 141L, 70L], Rows().Select(r => r.Paid));
        Assert.True(Rows().Sum(r => r.Paid) <= 1275);
        Assert.Equal(283L, state.WebSell(ME, Rows()[0].Guid).Offer!.Refund);  // 40 % of 708, not of 944
    }

    [Fact]
    public void AnItemTheAccountOwnsIsNotGivenAndTheReducedPriceIsSplitOverTheCopiesThatAre()
    {
        Assert.True(state.GrantItems(ME, 2));  // the scope is one of each
        var before = Balance();
        BoughtBundle(true);
        var rows = Rows();
        Assert.Equal([1L, 3L, 8L], rows.Select(r => r.Item));
        var paid = (long)(before - Balance());
        Assert.True(rows.Sum(r => r.Paid) <= paid && rows.Sum(r => r.Paid) > paid - 3);
    }

    double Balance()
    {
        using var con = state.Store.Open(ME);
        return Convert.ToDouble(con.Scalar("SELECT amount FROM wallet WHERE account_id = $a AND currency = 'gm'"));
    }

    /// <summary>A bundle bought before this change: no rows, and its payment older than the mark of the first start with the rule.</summary>
    void LoseTheRows()
    {
        using var con = state.Store.Open(ME);
        con.Exec("DELETE FROM purchases WHERE account_id = $a AND guid > 200");
        con.Exec("UPDATE wallet_log SET ts = ts - 1000 WHERE account_id = $a AND summary = ?", State.PAYMENT);
    }

    void Sql(string sql, params object[] args)
    {
        using var con = state.Store.Open(ME);
        con.Exec(sql, args);
    }

    /// <summary>A bundle payment in the wallet history, long before the mark.</summary>
    void Pay(long ts, string currency, long paid, params long[] ids) =>
        Sql("INSERT INTO wallet_log (account_id, ts, currency, amount, after, summary, item_ids) VALUES ($a, ?, ?, ?, 0, ?, ?)", ts, currency, -paid, State.PAYMENT, "[" + string.Join(",", ids) + "]");

    /// <summary>Copies at consecutive guids, no `purchases` row.</summary>
    void Run(long guid, params long[] ids)
    {
        for (var j = 0; j < ids.Length; j++)
            Sql("INSERT INTO items (account_id, guid, item_id, slot, metadata, units) VALUES ($a, ?, ?, 0, '{}', NULL)", guid + j, ids[j]);
    }

    /// <summary>A copy bought alone at a known time.</summary>
    void Bought(long guid, long item, long ts)
    {
        Run(guid, item);
        Sql("INSERT INTO purchases (account_id, guid, item_id, currency, paid, ts, restored) VALUES ($a, ?, ?, 'gm', 10, ?, 0)", guid, item, ts);
    }

    JsonNode Total(List<string> lines) => JsonNode.Parse(lines[^1])!;

    [Fact]
    public void TheBackFillWritesTheSharesOfABundleBoughtBeforeOnceAndOnlyWhatItCanMatch()
    {
        BoughtBundle(true);
        var shares = Rows();
        LoseTheRows();
        Assert.Empty(Rows());

        var dry = state.BackfillBundleShares(apply: false);
        Assert.Empty(Rows());  // a dry run writes nothing
        Assert.Equal(dry, state.BackfillBundleShares(apply: false));  // and says the same twice
        var line = JsonNode.Parse(dry[0])!;
        Assert.Equal((1700L, 4), ((long)line["paid"]!, line["copies"]!.AsArray().Count));
        var total = JsonNode.Parse(dry[^1])!;
        Assert.Equal((1L, 1L, 4L, 1698L, 0L, false), ((long)total["accounts"]!, (long)total["payments"]!, (long)total["copies"]!, (long)total["gm"]!, (long)total["doubtful"]!, (bool)total["applied"]!));

        var applied = state.BackfillBundleShares(apply: true);
        Assert.Equal(dry[..^1], applied[..^1]);
        Assert.Equal(shares, Rows());  // the rows a purchase would have written
        Assert.Single(state.BackfillBundleShares(apply: true));  // a second run lists no payment, only the total
        Assert.Equal(shares, Rows());
        Assert.Equal(377L, state.WebSell(ME, shares[0].Guid).Offer!.Refund);
    }

    [Fact]
    public void TheBackFillLeavesWhatItCannotTellApart()
    {
        BoughtBundle(true);
        LoseTheRows();
        Run(205, 1, 2, 3, 8);  // the same items in the same order, no payment: two runs for one payment
        var lines = state.BackfillBundleShares(apply: true);
        Assert.Single(lines);
        Assert.Equal((0L, 1L), ((long)Total(lines)["copies"]!, (long)Total(lines)["doubtful"]!));
        Assert.Empty(Rows());
    }

    /// <summary>The wallet names the items, not the guids: a reward's run must not be taken for a payment whose own run is gone.</summary>
    [Fact]
    public void ARewardsRunIsNotTakenForAPaymentWhoseCopiesAreGone()
    {
        Pay(1000, "gm", 1700, 1, 2, 3, 8);
        Run(500, 1, 2, 3, 8);  // the only run left: whose is it?
        Sql("INSERT INTO wallet_log (account_id, ts, currency, amount, after, summary, item_ids) VALUES ($a, 2000, 'gm', 0, 0, 'Referral reward', '[1,2,3,8]')");
        var lines = state.BackfillBundleShares(apply: true);  // a reward of the same items is in the wallet too: two deliveries, one run
        Assert.Equal((0L, 1L), ((long)Total(lines)["copies"]!, (long)Total(lines)["doubtful"]!));
        Assert.Empty(Rows());

        Sql("DELETE FROM wallet_log WHERE account_id = $a AND summary = 'Referral reward'");
        Bought(400, 1, 1500);  // a copy bought alone after the payment, below the run: a delivery of 1000 cannot be above it
        lines = state.BackfillBundleShares(apply: true);
        Assert.Equal((0L, 1L), ((long)Total(lines)["copies"]!, (long)Total(lines)["doubtful"]!));
        Assert.Single(Rows());  // the copy bought alone only

        Sql("DELETE FROM items WHERE account_id = $a AND guid BETWEEN 500 AND 503");
        Run(300, 1, 2, 3, 8);  // below the copy bought after (400): where a delivery of 1000 can be
        lines = state.BackfillBundleShares(apply: true);
        Assert.Equal((4L, 0L), ((long)Total(lines)["copies"]!, (long)Total(lines)["doubtful"]!));
    }

    [Theory]
    [InlineData(2000L, 0L, 1L)]  // a restore that replaced the profile after the payment: what is left is not what it delivered
    [InlineData(500L, 4L, 0L)]   // a restore before the payment changes nothing
    public void APaymentFromBeforeARestoreThatReplacedTheProfileIsLeft(long restoreTs, long copies, long doubtful)
    {
        Pay(1000, "gm", 1700, 1, 2, 3, 8);
        Run(500, 1, 2, 3, 8);
        Sql("INSERT INTO restore_audit (account_id, ts, zip_sha256, mode, report) VALUES ($a, ?, 'abc', 'my-account', 'account: profile replaced')", restoreTs);
        var lines = state.BackfillBundleShares(apply: false);
        Assert.Equal((copies, doubtful), ((long)Total(lines)["copies"]!, (long)Total(lines)["doubtful"]!));
    }

    [Fact]
    public void APurchaseMadeAfterTheRuleIsNeverReadAndTheOldOneIsFilledInAcrossReruns()
    {
        BoughtBundle(true);  // the old purchase: its rows go
        LoseTheRows();
        var fresh = BoughtBundle(false);  // after the rule: its rows come with it (the scope is owned: three copies)
        var proven = Rows();
        Assert.Equal(3, proven.Count);

        var applied = state.BackfillBundleShares(apply: true);
        Assert.Equal((1L, 4L, 0L, 0L), ((long)Total(applied)["payments"]!, (long)Total(applied)["copies"]!, (long)Total(applied)["doubtful"]!, (long)Total(applied)["noCopies"]!));
        Assert.Equal(7, Rows().Count);
        Assert.Equal(proven, Rows().Where(r => fresh.Contains(r.Guid)));  // the new rows are the purchase's own

        var again = state.BackfillBundleShares(apply: true);
        Assert.Equal((0L, 1L), ((long)Total(again)["payments"]!, (long)Total(again)["done"]!));  // the filled-in payment is done, not read again
        Assert.Equal(7, Rows().Count);

        Sql("DELETE FROM items WHERE account_id = $a AND guid BETWEEN ? AND ?", fresh[0], fresh[^1]);  // its copies are gone (sold or lost) ...
        Sql("DELETE FROM purchases WHERE account_id = $a AND guid BETWEEN ? AND ?", fresh[0], fresh[^1]);
        Run(900_000, 1, 2, 3, 8);  // ... and a reward of the same items sits where nothing proves it
        var third = state.BackfillBundleShares(apply: true);
        Assert.Equal(0L, (long)Total(third)["copies"]!);  // a payment after the rule is never tied to it
        Assert.Equal(4, Rows().Count);
    }

    [Fact]
    public void AnItemWithoutAPositivePriceHasNoShareAndTheSharesNeverPassThePricePaid()
    {
        Assert.NotNull(state.WebBuy(ME, 32, true, 1, gms: false));  // 100 em$: item 1 weighs 100, item 4 weighs -50
        Assert.Equal([100L, 0L], Rows().Select(r => r.Paid));
        Assert.True(Rows().Sum(r => r.Paid) <= 100);
    }
}
