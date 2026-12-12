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
           {"id": 8, "name": "Test Ammo", "cat": 3, "subcat": {"id": 0}, "price": 10, "silver_price": 170, "hidden": 0, "units": {"count": 10, "name": "rounds"}, "inventory": {}, "fit": {}}],
         "categories": [{"id": 1, "title": "Weapons", "subcategories": [{"id": 0, "title": "Rifles"}], "default": 0}],
         "bundles": [{"id": 31, "name": "Test Pack", "price": 100.0, "items": [1, 2, 3, 8]}]}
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

    /// <summary>The rows a bundle bought before this change lacks: dropped here, then written by the back-fill.</summary>
    void LoseTheRows()
    {
        using var con = state.Store.Open(ME);
        con.Exec("DELETE FROM purchases WHERE account_id = $a AND guid > 200");
    }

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
        Assert.Equal(1, state.BackfillBundleShares(apply: true).Count);  // a second run lists no payment, only the total
        Assert.Equal(shares, Rows());
        Assert.Equal(377L, state.WebSell(ME, shares[0].Guid).Offer!.Refund);
    }

    [Fact]
    public void TheBackFillLeavesWhatItCannotTellApart()
    {
        BoughtBundle(true);
        LoseTheRows();
        using (var con = state.Store.Open(ME))  // the same items in the same order, no payment: two runs for one payment
            foreach (var (guid, item) in new[] { (205L, 1L), (206L, 2L), (207L, 3L), (208L, 8L) })
                con.Exec("INSERT INTO items (account_id, guid, item_id, slot, metadata, units) VALUES ($a, ?, ?, 0, '{}', NULL)", guid, item);
        var lines = state.BackfillBundleShares(apply: true);
        Assert.Single(lines);
        Assert.Equal((0L, 1L), ((long)JsonNode.Parse(lines[0])!["copies"]!, (long)JsonNode.Parse(lines[0])!["doubtful"]!));
        Assert.Empty(Rows());
    }
}
