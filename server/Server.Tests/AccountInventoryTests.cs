using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>GET /account/inventory: the signed-in player's own items with the catalogue's names and categories.</summary>
public class AccountInventoryTests : StateTestBase
{
    static readonly JsonObject Cfg = new(Replay.HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));

    // item 0 is a real item; item 2 is counted (a refill with units); item 3 is not in the catalogue's categories
    const string Catalogue = """
        {"species": [], "reserves": [], "locations": [],
         "items": [
           {"id": 0, "name": "Test Rifle", "variationname": "Blue", "subcat": {"id": 4}, "price": 100, "inventory": {}, "fit": {}},
           {"id": 2, "name": "Test Refill", "subcat": {"id": 5}, "price": 5, "units": {"count": 3, "name": "uses"}, "inventory": {}, "fit": {}},
           {"id": 3, "name": "Test Loose", "price": 5, "inventory": {}, "fit": {}},
           {"id": 746, "name": "Classy Lodge", "define": "TROPHY_LODGE_CLASSY", "type": 32, "client_type": 4, "price": 50, "inventory": {"slots": [0]}, "fit": {}, "ownMultiple": true, "subcat": {"id": 87}},
           {"id": 780, "name": "Rustic Lodge", "define": "TROPHY_LODGE_RUSTIC", "type": 32, "client_type": 4, "price": 50, "inventory": {"slots": [0]}, "fit": {}, "ownMultiple": true, "subcat": {"id": 87}}],
         "categories": [{"id": 1, "title": "Weapons", "subcategories": [{"id": 4, "title": "Rifles"}], "default": 4},
                        {"id": 2, "title": "Supplies", "subcategories": [{"id": 5, "title": "Refills"}], "default": 5}],
         "bundles": []}
        """;

    [Fact]
    public async Task AnAccountSeesItsOwnItemsAndNobodyElsesDo()
    {
        state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, (JsonObject)JsonNode.Parse(Catalogue)!, LOCALE, TEXTURES, offline: false);
        await using var server = await Loopback.StartAsync(new Replay.Game(Cfg, state, tmp), tmp);
        Assert.True(state.GrantItems(ME, 0));
        Assert.True(state.GrantItems(ME, 2));
        using (var con = state.Store.Open(ME))
        {
            con.Exec("UPDATE items SET slot = 4 WHERE account_id = $a AND item_id = 0");
            con.Exec("UPDATE items SET metadata = json_set(metadata, '$.expires', 1800000000) WHERE account_id = $a AND item_id = 2");
        }
        var other = state.Store.NextServerId();
        state.CreateAccount(other, "Other", "76561190000001000");
        string Cookie(long id) => $"{SignIn.SessionCookie}={state.Store.CreateWebSession(id, TimeSpan.FromHours(1))}";
        Task<Reply> Get(params (string, string)[] headers) => server.SendAsync("GET", "web.test", "/account/inventory", headers);

        Assert.Equal(401, (await Get()).Status);
        var mine = JsonNode.Parse((await Get(("Cookie", Cookie(ME)))).Body)!["items"]!.AsArray();
        Assert.Equal(["0 Test Rifle Blue 4 Rifles  4 true ", "2 Test Refill  5 Refills 3 0 false 1800000000"],
            mine.TakeLast(2).Select(i => $"{i!["id"]} {i["name"]} {i["variant"]} {i["category"]} {i["categoryName"]} {i["units"]} {i["slot"]} {i["equipped"]} {i["expires"]}"));
        // a new account has its starter items only: none of the two granted to ME
        var theirs = JsonNode.Parse((await Get(("Cookie", Cookie(other)))).Body)!["items"]!.AsArray();
        Assert.DoesNotContain(theirs, i => (long)i!["id"]! is 0 or 2);
    }

    // #1582: the original gave sub-category 117 no text, its title is its own key; the name comes from the define its items carry. A sub-category that has a title keeps it, one whose items have no define keeps its key.
    [Fact]
    public void ASubCategoryTitledByItsOwnKeyIsNamedFromItsDefineInTheInventoryAndTheStore()
    {
        var catalogue = (JsonObject)JsonNode.Parse("""
            {"species": [], "reserves": [], "locations": [],
             "items": [
               {"id": 1183, "name": "Test Jacket", "subcat": {"id": 117, "define": "EVENT_ITEMS_WHITERIME_COMING", "name": "item_subCategory_117"}, "price": 5, "inventory": {}, "fit": {}},
               {"id": 1226, "name": "Test Tent", "subcat": {"id": 117, "define": "EVENT_ITEMS_WHITERIME_COMING", "name": "item_subCategory_117"}, "price": 5, "inventory": {}, "fit": {}},
               {"id": 57, "name": "Test Beard", "subcat": {"id": 57, "define": "MOVEMBER_ITEMS", "name": "Movember"}, "price": 5, "inventory": {}, "fit": {}},
               {"id": 900, "name": "Test Nameless", "subcat": {"id": 118}, "price": 5, "inventory": {}, "fit": {}}],
             "categories": [{"id": 11, "title": "Event Items", "default": 57, "subcategories": [{"id": 57, "title": "Movember"}, {"id": 117, "title": "item_subCategory_117"}, {"id": 118, "title": "item_subCategory_118"}]}],
             "bundles": []}
            """)!;
        var s = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, catalogue, LOCALE, TEXTURES, offline: false);
        foreach (var id in new long[] { 1183, 57, 900 })
            Assert.True(s.GrantItems(ME, id));
        var named = s.WebInventory(ME)["items"]!.AsArray().Where(i => (long)i!["id"]! is 1183 or 57 or 900).ToDictionary(i => (long)i!["id"]!, i => (string)i!["categoryName"]!);
        Assert.Equal(new() { [1183] = "Whiterime Coming", [57] = "Movember", [900] = "item_subCategory_118" }, named);
        Assert.Equal(["Movember", "Whiterime Coming", "item_subCategory_118"], s.StoreCatalogue()["categories"]!.AsArray().Single()!["children"]!.AsArray().Select(c => (string)c!["name"]!));
    }

    // #1362: a restore brings the lodges and no lodge items; the store counts the inventory's rows of an item, so each lodge is a row (guid 0, no sale) of its item
    [Fact]
    public async Task ARestoredLodgeWithNoItemIsOneOwnedCopyOfItsItem()
    {
        state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, (JsonObject)JsonNode.Parse(Catalogue)!, LOCALE, TEXTURES, offline: false);
        await using var server = await Loopback.StartAsync(new Replay.Game(Cfg, state, tmp), tmp);
        using (var con = state.Store.Open(ME))
        {
            con.Begin();
            foreach (var (id, type) in new[] { (3, 746), (4, 780), (5, 9999) })  // 9999 is no lodge item: not counted
            {
                var lodge = new JsonObject { ["id"] = id, ["name"] = "lodge " + id, ["lodge_type_id"] = type, ["locked"] = false, ["style_id"] = 0 };
                PlayerRows.AddLodge(con, State.LodgeList, id.ToString(), lodge);
                PlayerRows.AddLodge(con, State.LodgeOne, id.ToString(), lodge.DeepClone());
            }
            con.Commit();
        }
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={state.Store.CreateWebSession(ME, TimeSpan.FromHours(1))}");
        async Task<Dictionary<long, int>> Owned() => (await server.SendAsync("GET", "web.test", "/account/inventory", [cookie])).Body is var body
            ? JsonNode.Parse(body)!["items"]!.AsArray().Where(i => (long)i!["id"]! is 746 or 780 or 9999).GroupBy(i => (long)i!["id"]!).ToDictionary(g => g.Key, g => g.Count()) : [];

        Assert.Equal(new() { [746] = 1, [780] = 1 }, await Owned());
        var rows = JsonNode.Parse((await server.SendAsync("GET", "web.test", "/account/inventory", [cookie])).Body)!["items"]!.AsArray().Where(i => (long)i!["id"]! is 746 or 780);
        Assert.All(rows, i => { Assert.Equal(0, (long)i!["guid"]!); Assert.Null(i["sell"]); });
        Assert.True(state.GrantItems(ME, 780));  // buying one more is one more lodge: the item row and its lodge, so 2
        Assert.Equal(new() { [746] = 1, [780] = 2 }, await Owned());
        using var after = state.Store.Open(ME);
        Assert.Equal(1L, after.Scalar("SELECT COUNT(*) FROM items WHERE account_id = $a AND item_id IN (746, 780)"));  // no item was added for the restored lodges
    }
}
