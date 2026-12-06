using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>#1473: a restore keeps the items the account bought in the store here (a bow 6101, a sight 6102, a stack 6103, a lamp 6104 that is limited to one, a lodge 780 that is limited to one, a bundle 21),
/// refunds the ones its limits or its lodges refuse, leaves the wallet alone, and `admin restore-repair` gives back what the restores before the change lost.
/// ME owns the start items 512 (guid 100) and 10 (guid 200) and has 182 em$ and 33 gm$; the zip's lodge is 61.</summary>
public class RestoreKeepTests : StateTestBase
{
    static JsonObject Item(int id, string name, string fields) => O($$"""
        {"id": {{id}}, "name": "{{name}}", "description": "", "define": "TEST_{{id}}", "type": 1, "group": 1, "cat": 7, "client_type": 99, "image": "x", "variationname": null, "fit": {},
         "inventory": {"slots": [0], "capacity": 0, "weight": 1}, "subcat": {"id": 0}, "hidden": 0, "notbuyable": 0, {{fields}}}
        """);

    /// <summary>The store items of these tests, added to a catalogue (`ownMultiple` false is a limit of one copy).</summary>
    internal static void AddStoreItems(JsonObject app)
    {
        var items = app["items"]!.AsArray();
        items.Add(Item(6101, "Test Bow", "\"price\": 100, \"silver_price\": 1700, \"ownMultiple\": false"));
        items.Add(Item(6102, "Test Sight", "\"price\": 10, \"silver_price\": 170, \"ownMultiple\": true"));
        items.Add(Item(6103, "Test Refill", "\"price\": 5, \"silver_price\": 85, \"ownMultiple\": true, \"units\": {\"count\": 25, \"name\": \"uses\"}"));
        items.Add(Item(6104, "Test Lamp", "\"price\": 20, \"silver_price\": 300, \"ownMultiple\": false"));
        items.Add(Item(6106, "Test Spare", "\"price\": 100, \"silver_price\": 1700, \"ownMultiple\": true"));
        items.Add(Item(6109, "Test Pack A", "\"price\": 30, \"ownMultiple\": true"));
        items.Add(Item(6110, "Test Pack B", "\"price\": 30, \"ownMultiple\": true"));
        items.Add(O("""
            {"id": 780, "name": "Rustic Lodge", "description": "", "define": "TROPHY_LODGE_RUSTIC", "type": 32, "group": 19, "cat": 19, "client_type": 4, "image": "x", "variationname": null, "units": null, "fit": {},
             "inventory": {"slots": [0], "capacity": 0, "weight": 0}, "price": 50, "silver_price": 100, "notbuyable": 0, "ownMultiple": false, "subcat": {"id": 87}, "hidden": 0}
            """));
        app["bundles"] = JsonNode.Parse("""[{"id": 21, "name": "Test Pack", "price": 60.0, "items": [6109, 6110]}]""");
    }

    public RestoreKeepTests()
    {
        var app = APP;
        AddStoreItems(app);
        app["items"]!.AsArray().Add(O("""
            {"id": 500, "name": "Test Ammo", "description": "", "define": "TEST_AMMO", "type": 2, "group": 1, "cat": 1, "client_type": 1, "image": "ammo", "variationname": null, "units": {"count": 50}, "fit": {},
             "inventory": {"slots": [0, 1], "capacity": 0, "weight": 10}}
            """));
        state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, app, LOCALE, TEXTURES, offline: false);
        state.Give(ME, "em", 1000);
        state.Give(ME, "gm", 5000);
    }

    void Buy(long item, bool gms = false, int count = 1) => Assert.NotNull(state.WebBuy(ME, item, false, count, gms));

    /// <summary>A backup with a wallet of 5,000 em$ and 2,000 gm$ (nothing of the account's wallet is under it) and these extra copies (slot 0) and, as the one lodge, `lodge` (a JSON object, null: the default untyped lodge 61).</summary>
    string Zip(string inventory = "", string? lodge = null)
    {
        var zip = TestZip.Own("\"ems\":5000.0,\"gms\":2000.0");
        if (inventory != "")
            zip.Replace("Inventory_dict.json", $$"""{"500":[{"id":9001,"slot":1,"units":3,"metadata":{},"location":null}], {{inventory}}}""");
        if (lodge is not null)
            zip.Replace("game_user_1001_lodges.json", $"[{lodge}]");
        return zip.Write(tmp);
    }

    static string Copy(long id, long guid, string units = "0") => $"\"{id}\":[{{\"id\":{guid},\"slot\":0,\"units\":{units},\"metadata\":{{}},\"location\":null}}]";

    List<(long Guid, long Item, long Slot, object Units)> Held(long account = ME)
    {
        using var con = state.Store.Open(account);
        return [.. con.Rows("SELECT guid, item_id, slot, units FROM items WHERE account_id = $a ORDER BY guid").Select(r => ((long)r[0], (long)r[1], (long)r[2], r[3]))];
    }

    long[] Owned(long item) => [.. Held().Where(i => i.Item == item).Select(i => i.Guid)];

    object? One(string sql, params object[] args)
    {
        using var con = state.Store.Open(ME);
        return con.Scalar(sql, args);
    }

    /// <summary>The rows of `purchases` as `guid currency paid restored`.</summary>
    string Marks(params long[] guids)
    {
        using var con = state.Store.Open(ME);
        return string.Join(", ", guids.Select(g => con.Rows("SELECT currency, paid, restored FROM purchases WHERE account_id = $a AND guid = ?", g) is [var r] ? $"{g} {r[0]} {r[1]} {r[2]}" : $"{g} none"));
    }

    string[] LodgeIds(long account = ME)
    {
        using var con = state.Store.Open(account);
        return [.. con.Rows("SELECT id FROM lodges WHERE account_id = $a AND source = ? ORDER BY CAST(id AS INTEGER)", State.LodgeList).Select(r => (string)r[0])];
    }

    /// <summary>The account's lodges of that type (a lodge counts once by id).</summary>
    long LodgesOfType(long type)
    {
        using var con = state.Store.Open(ME);
        return (long)con.Scalar("SELECT COUNT(DISTINCT id) FROM lodges WHERE account_id = $a AND json_extract(node, '$.lodge_type_id') = ?", type)!;
    }

    string Node(string id, string source = State.LodgeOne)
    {
        using var con = state.Store.Open(ME);
        return (string)con.Scalar("SELECT node FROM lodges WHERE account_id = $a AND source = ? AND id = ?", source, id)!;
    }

    [Fact]
    public void TestAnUploadKeepsTheItemsBoughtHereAndTheStartKitIsNotDuplicated()
    {
        Buy(6101);
        Buy(6102, gms: true);
        var result = Restorer.Import(state, Zip(), ME, tmp);
        Assert.Contains("bought here, put back: 2 kept, 0 refunded (0 em, 0 gm)", result.Report);
        var (bow, sight) = (Owned(6101).Single(), Owned(6102).Single());
        Assert.Equal(0L, Held().Single(i => i.Guid == bow).Slot);  // kept copies go to the lodge
        Assert.Equal("9001 gm 0 1", Marks(9001));  // the zip's copy is marked restored
        Assert.Equal($"{bow} em 100 0, {sight} gm 170 0", Marks(bow, sight));  // tied to what was paid, not restored
        Assert.Equal((1, 1), (Owned(512).Length, Owned(10).Length));  // the kit is as a new account's: one each
        Eq("""{"em": 5000.0, "gm": 2000.0}""", state.Wallet(ME));  // the zip's wallet, no refund, no floor
        var (offer, _, why) = state.WebSell(ME, bow);  // a kept copy sells back for what it cost
        Assert.Equal(("em", 40L, ""), (offer?.Currency, offer?.Refund, why));
    }

    [Fact]
    public void TestAStackBoughtHereAddsItsUnitsToTheRestoredOnes()
    {
        Buy(6103, count: 2);  // two boxes of 25
        Restorer.Import(state, Zip(Copy(6103, 9301, "7")), ME, tmp);
        var rows = Held().Where(i => i.Item == 6103).ToList();
        Assert.Equal([7L, 25L, 25L], rows.Select(r => Convert.ToInt64(r.Units)).Order());  // 57 units in all
        Assert.All(rows, r => Assert.Equal(0L, r.Slot));
        Assert.Equal(2, rows.Count(r => r.Guid != 9301));
    }

    [Fact]
    public void TestACopyOverItsLimitIsRefundedInTheCurrencyPaid()
    {
        Buy(6101);                // 100 em$
        Buy(6104, gms: true);     // 300 gm$
        var result = Restorer.Import(state, Zip($"{Copy(6101, 9201)}, {Copy(6104, 9202)}"), ME, tmp);
        Assert.Equal([9201L], Owned(6101));  // only the restored copies: one of each is the limit
        Assert.Equal([9202L], Owned(6104));
        Eq("""{"em": 5100.0, "gm": 2300.0}""", state.Wallet(ME));  // the zip's wallet and the prices, each in its own currency
        Assert.Contains("bought here, put back: 0 kept, 2 refunded (100 em, 300 gm)", result.Report);
        using var con = state.Store.Open(ME);
        Assert.Equal(["em|100|[6101]", "gm|300|[6104]"], con.Rows("SELECT currency, amount, item_ids FROM wallet_log WHERE account_id = $a AND summary LIKE ? ORDER BY n", State.REFUNDED + "%")
            .Select(r => $"{r[0]}|{r[1]}|{r[2]}"));
        Assert.Equal(1L, con.Scalar("SELECT COUNT(*) FROM wallet_log WHERE account_id = $a AND summary = ?", State.REFUNDED + "Test Bow"));
    }

    [Fact]
    public void TestABundlesItemsAndTheKitAreReplacedAsBefore()
    {
        Assert.NotNull(state.WebBuy(ME, 21, true, 1));  // a bundle: no purchase row ties its copies to a price
        Assert.Equal((1, 1), (Owned(6109).Length, Owned(6110).Length));
        Restorer.Import(state, Zip(), ME, tmp);
        Assert.Equal((0, 0), (Owned(6109).Length, Owned(6110).Length));
    }

    [Fact]
    public void TestABoughtLodgeOfATypeTheRestoreHasIsRefundedItsTrophiesComeBackUnmountedAndItsIdIsRetired()
    {
        Buy(780);  // lodge 10,000,000
        Assert.Equal(["10000000"], LodgeIds());
        using (var con = state.Store.Open(ME))
            con.Exec("INSERT INTO harvests (account_id, kill_id, body) VALUES ($a, 30, ?)", """{"species": 2, "score": 5, "taxidermized": true}""");
        Assert.Equal(200, state.SaveLodge(ME, 10000000, """{"animal_slots": [{"slot_id": 1, "trophy_id": 30, "pose_id": 0}], "weapon_slots": []}"""u8.ToArray()));  // a harvest made here, mounted in it
        Assert.Equal(10000000L, JsonNode.Parse(state.TrophiesReply(ME))!.AsArray().Single(t => (long)t!["id"]! == 30)!["lodge_id"]!.GetValue<long>());
        using (var con = state.Store.Open(ME))
            con.Exec("UPDATE restore_keep SET lodge_last = 0");  // a lodge granted before the counter was kept: only the refund's retirement guards its id
        var restoredLodge = """{"id": 61, "name": "Restored", "lodge_type_id": 780, "locked": false, "style_id": 1, "animal_slots": [{"slot_id": 1, "trophy_id": 81}], "weapon_slots": []}""";
        var result = Restorer.Import(state, Zip(lodge: restoredLodge), ME, tmp);
        Assert.Contains("bought here, put back: 0 kept, 1 refunded (50 em, 0 gm)", result.Report);
        Assert.Empty(Owned(780));
        Assert.Equal(["61"], LodgeIds());  // the restored lodge only, and no second one made for the item
        Assert.Equal(1L, LodgesOfType(780));
        Assert.Equal(81L, JsonNode.Parse(Node("61", State.LodgeList))!["animal_slots"]![0]!["trophy_id"]!.GetValue<long>());  // the restored lodge keeps its trophies
        var harvest = JsonNode.Parse(state.TrophiesReply(ME))!.AsArray().Single(t => (long)t!["id"]! == 30)!;
        Assert.Null(harvest["lodge_id"]);  // the harvest is a trophy again, in no lodge
        Eq("""{"em": 5050.0, "gm": 2000.0}""", state.Wallet(ME));
        Buy(780);
        Assert.Equal(["61", "10000001"], LodgeIds());  // the retired id is not handed out again
    }

    [Fact]
    public void TestABoughtLodgeTheRestoreHasNoTypeOfIsKeptWithItsIdAndItsTrophiesAndNoSecondLodgeIsMade()
    {
        Buy(780);
        using (var con = state.Store.Open(ME))
            con.Exec("INSERT INTO harvests (account_id, kill_id, body) VALUES ($a, 30, ?)", """{"species": 2, "score": 5, "taxidermized": true}""");
        Assert.Equal(200, state.SaveLodge(ME, 10000000, """{"name": "mine", "animal_slots": [{"slot_id": 1, "trophy_id": 30, "pose_id": 0}], "weapon_slots": []}"""u8.ToArray()));
        var (list, one) = (Node("10000000", State.LodgeList), Node("10000000"));
        var other = state.Store.NextServerId();
        state.CreateAccount(other, "other", "76561190000000777");
        Assert.NotNull(state.WebBuy(other, 780, false, 1));  // another player's lodge: 10,000,001
        var bought = Owned(780).Single();
        var result = Restorer.Import(state, Zip(), ME, tmp);  // the zip's lodge 61 is of no type
        Assert.Contains("bought here, put back: 1 kept, 0 refunded", result.Report);
        Assert.Equal(["61", "10000000"], LodgeIds());  // the restored id as restored, the bought lodge's own id
        Assert.Equal((list, one), (Node("10000000", State.LodgeList), Node("10000000")));  // both rows as they were: its name and its mounted harvest
        Assert.Equal(1L, LodgesOfType(780));  // the lodge pass made none for the kept item
        Assert.Equal($"{Owned(780).Single()} em 50 0", Marks(Owned(780).Single()));
        Assert.Equal(10000000L, JsonNode.Parse(state.TrophiesReply(ME))!.AsArray().Single(t => (long)t!["id"]! == 30)!["lodge_id"]!.GetValue<long>());
        Assert.Equal(["10000001"], LodgeIds(other));
        Assert.NotEqual(0L, bought);
    }

    [Fact]
    public void TestABoughtLodgeIsRefundedWhenTheRestoreBringsTheItemAndItsLodgeIsMadeOnceUnderANewId()
    {
        Buy(780);
        var result = Restorer.Import(state, Zip(Copy(780, 9400)), ME, tmp);  // the item without a lodge row, as a claim brings it
        Assert.Contains("bought here, put back: 0 kept, 1 refunded (50 em, 0 gm)", result.Report);
        Assert.Equal([9400L], Owned(780));
        Assert.Equal(["10000001"], LodgeIds().Where(i => i != "61"));  // the pass made the restored item's lodge: a new id, never the refunded one's
        Assert.Equal(1L, LodgesOfType(780));
    }

    // ---- admin restore-repair

    /// <summary>What a restore before this change did: the bought copies, their marks and the account's lodges are gone, the audit row says the profile was replaced, and the payments are older than it. The wallet keeps its balance (the floor refilled gm$).</summary>
    void OldRestore()
    {
        using var con = state.Store.Open(ME);
        con.Begin();
        con.Exec("DELETE FROM items WHERE account_id = $a AND (item_id >= 6000 OR item_id = 780)");
        con.Exec("DELETE FROM purchases WHERE account_id = $a");
        con.Exec("DELETE FROM lodges WHERE account_id = $a");
        con.Exec("UPDATE wallet_log SET ts = ts - 1000 WHERE account_id = $a");
        PlayerRows.AddAudit(con, "abc", "my-account", "account: profile replaced\n");
        con.Exec("UPDATE restore_audit SET ts = ts - 500 WHERE account_id = $a");  // before the rule started (`restore_keep.since`, when the store was made)
        con.Commit();
    }

    static JsonObject[] Lines(IEnumerable<string> lines) => [.. lines.Select(l => JsonNode.Parse(l)!.AsObject())];

    [Fact]
    public void TestTheRepairListsWhatARestoreLostAndGivesItBackOnceAtTheirPrices()
    {
        Buy(6101);
        Buy(6102, gms: true);
        Buy(6104, gms: true);
        Buy(6106);
        Buy(6103);  // a stack: a copy used up leaves no trace, so none is given back
        Assert.NotNull(state.WebBuy(ME, 21, true, 1));  // a bundle
        Assert.NotNull(state.WebSell(ME, Owned(6106).Single()).Balance);  // sold back before the restore: not given back
        OldRestore();
        var wallet = state.Wallet(ME)!.ToJsonString();

        var dry = Lines(state.RepairRestores(apply: false));
        Assert.Equal([6101L, 6102L, 6104L], dry[..^1].Select(l => (long)l["item"]!));
        Assert.All(dry[..^1], l => Assert.Equal((1, 1, 0), ((int)l["count"]!, (int)l["given"]!, (int)l["refunded"]!)));
        Assert.Equal(("Test Bow", 0L), ((string)dry[0]["name"]!, (long)dry[0]["refundEm"]!));
        Assert.Equal((1, 3, 0, 1, 1, false), ((int)dry[^1]["accounts"]!, (int)dry[^1]["given"]!, (int)dry[^1]["refunded"]!, (int)dry[^1]["skippedConsumables"]!, (int)dry[^1]["skippedBundles"]!, (bool)dry[^1]["applied"]!));
        Assert.Empty(Owned(6101));  // a dry run writes nothing

        var done = Lines(state.RepairRestores(apply: true));
        Assert.Equal(dry[..^1].Select(l => l.ToJsonString()), done[..^1].Select(l => l.ToJsonString()));  // the same lines
        Assert.Equal((1, 1, 1), (Owned(6101).Length, Owned(6102).Length, Owned(6104).Length));
        Assert.Equal((0, 0, 0), (Owned(6106).Length, Owned(6103).Length, Owned(6109).Length));
        Assert.Equal(wallet, state.Wallet(ME)!.ToJsonString());  // no refund, and no gm$ taken back
        Assert.Equal($"{Owned(6101).Single()} em 100 0, {Owned(6102).Single()} gm 170 0", Marks(Owned(6101).Single(), Owned(6102).Single()));  // bought here again: they sell back, and a restore keeps them
        var (offer, _, why) = state.WebSell(ME, Owned(6102).Single());
        Assert.Equal(("gm", 68L, ""), (offer?.Currency, offer?.Refund, why));

        var again = Lines(state.RepairRestores(apply: true));
        Assert.Single(again);  // a second run lists nothing
        Assert.Equal((0, 0, 0), ((int)again[0]["accounts"]!, (int)again[0]["given"]!, (int)again[0]["refunded"]!));
    }

    [Fact]
    public void TestTheRepairIgnoresARestoreThatAlreadyKeptWhatWasBought()
    {
        Buy(6101);
        Buy(6102, gms: true);
        Restorer.Import(state, Zip(Copy(6101, 9201)), ME, tmp);  // the bow is refunded (limit), the sight kept: a restore of this version
        using (var con = state.Store.Open(ME))
            con.Exec("UPDATE wallet_log SET ts = ts - 1000 WHERE account_id = $a");  // the payments are older than the restore, as they would be
        var (items, wallet) = (Held().Count, state.Wallet(ME)!.ToJsonString());
        var lines = Lines(state.RepairRestores(apply: true));
        Assert.Single(lines);  // nothing to list: not given twice, not refunded twice
        Assert.Equal((items, wallet), (Held().Count, state.Wallet(ME)!.ToJsonString()));
    }

    [Fact]
    public void TestTheRepairRefundsACopyOverItsLimitAndALodgeOfATypeTheAccountHas()
    {
        Buy(6101);
        Buy(780);  // lodge 10,000,000
        Buy(6102);
        OldRestore();
        using (var con = state.Store.Open(ME))  // the restore left a bow (the limit is one) and a lodge of the rustic type
        {
            con.Exec("INSERT INTO items (account_id, guid, item_id, slot, metadata, units) VALUES ($a, 9201, 6101, 0, '{}', NULL)");
            con.Exec("INSERT INTO lodges (account_id, source, id, node) VALUES ($a, ?, '61', ?)", State.LodgeList, """{"id": 61, "lodge_type_id": 780, "name": "Restored"}""");
        }
        var em = (double)state.Wallet(ME)!["em"]!;
        var lines = Lines(state.RepairRestores(apply: true));
        Assert.Equal([780L, 6101L, 6102L], lines[..^1].Select(l => (long)l["item"]!));
        Assert.Equal([(0, 1, 50L), (0, 1, 100L), (1, 0, 0L)], lines[..^1].Select(l => ((int)l["given"]!, (int)l["refunded"]!, (long)l["refundEm"]!)));
        Assert.Equal([9201L], Owned(6101));  // the restored bow only
        Assert.Empty(Owned(780));
        Assert.Equal(["61"], LodgeIds());  // no lodge made for the refunded item
        Assert.Single(Owned(6102));
        Assert.Equal(em + 100 + 50, (double)state.Wallet(ME)!["em"]!);  // the bow's and the lodge's prices, in em$
        Assert.Equal((2, 0, 150L), ((int)lines[^1]["refunded"]!, (int)lines[^1]["skippedBundles"]!, (long)lines[^1]["refundEm"]!));
    }

    [Fact]
    public void TestTheRepairMakesALostLodgeAgainUnderANewIdFromTheCounter()
    {
        Buy(780);  // lodge 10,000,000, the highest id: once it is gone the plain counter would give it again
        OldRestore();
        Assert.Empty(LodgeIds());
        var lines = Lines(state.RepairRestores(apply: true));
        Assert.Equal((780L, 1), ((long)lines[0]["item"]!, (int)lines[0]["given"]!));
        Assert.Equal(["10000001"], LodgeIds());  // never the old id, never one below 10,000,000
        Assert.Equal(1L, LodgesOfType(780));
        Assert.Equal(10000001L, One("SELECT lodge_last FROM restore_keep"));
    }
}
