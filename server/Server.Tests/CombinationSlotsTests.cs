using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>#1680: on a combination gun (the Drilling, 720) the slot's barrel decides which ammunition fits: the shells (810, 811 and the built 812, one sub-category) go in 8 to 10, the rifle round (813, its own
/// sub-category) in 40 to 42. The sample defines 810, 811 and 813 with their lists, 812 is built from the catalogue; 830 is an ammunition no combination gun takes, 721 a weapon with no fit list.</summary>
public class CombinationSlotsTests : StateTestBase
{
    const long Drilling = 720, Other = 721, Slug = 812, Round = 813;

    /// <summary>The round is listed first, so a sibling picked without a sub-category match would give the slug the round's slots.</summary>
    static JsonObject Catalogue(bool subcategories = true)
    {
        var app = APP;
        foreach (var (id, cat, subcat, fit) in new (long, int, int, string)[]
                 {
                     (Drilling, 1, 10, """{"3": [{"id": 813}, {"id": 810}, {"id": 811}, {"id": 812}]}"""), (Other, 1, 10, "{}"),
                     (810, 3, 30, "{}"), (811, 3, 30, "{}"), (812, 3, 30, "{}"), (813, 3, 31, "{}"), (830, 3, 32, "{}"),
                 })
        {
            var sub = subcategories ? "\"subcat\": {\"id\": " + subcat + "}," : "";
            app["items"]!.AsArray().Add(O($$"""
                {"id": {{id}}, "name": "Test Item {{id}}", "description": "", "define": "TEST_ITEM_{{id}}", "type": {{cat}}, "group": 1, "cat": {{cat}}, "client_type": 1, "image": "x", "variationname": null,
                 "units": null, "fit": {{fit}}, "inventory": {"slots": [0, 1, 2, 3, 4, 8, 9, 10, 40, 41, 42], "capacity": 0, "weight": 1},
                 "price": 5, "silver_price": 100, "notbuyable": 0, "ownMultiple": true, {{sub}} "hidden": 0}
                """));
        }
        return app;
    }

    static JsonArray Sample() => new(
        O("""{"item_id": 720, "usesCombinationSlots": true, "fitItems": [], "allowedCombinationSlots": []}"""),
        O("""{"item_id": 810, "units": 10, "fitItems": [720], "allowedCombinationSlots": [8, 9, 10]}"""),
        O("""{"item_id": 811, "units": 10, "fitItems": [720], "allowedCombinationSlots": [8, 9, 10]}"""),
        O("""{"item_id": 813, "units": 10, "fitItems": [720], "allowedCombinationSlots": [40, 41, 42]}"""));

    State Make(JsonObject? connect = null, bool subcategories = true, bool unlimited = false) => state = new State(Db, Py.DumpBytes(connect ?? CONNECT), BASE, ICON, Catalogue(subcategories), LOCALE, TEXTURES, offline: false, sampleInfos: Sample()) { UnlimitedAmmo = unlimited };

    [Fact]
    public void TestUnlimitedAmmunitionArmsBothBarrelsOfAnEquippedCombinationGun()
    {
        Make(unlimited: true);
        Give(ME, (901, Drilling, 2));  // equipped, both ammunition slots empty (a park can leave them so)
        state.NoteLaunch(ME, "start=100&reserve=2"u8.ToArray());
        using var con = state.Store.Open(ME);
        Assert.Equal("810:8 813:40", string.Join(" ", con.Rows("SELECT item_id, slot FROM items WHERE account_id = $a AND slot IN (8, 40) ORDER BY slot").Select(r => $"{r[0]}:{r[1]}")));
        Assert.Empty(state.Misfits(con));
    }

    static string Rows(Db con, string where) => string.Join(" ", con.Rows($"SELECT guid, slot FROM items WHERE account_id = $a AND {where} ORDER BY guid").Select(r => $"{r[0]}:{r[1]}"));

    void Give(long account, params (long Guid, long Item, long Slot)[] rows)
    {
        using var con = state.Store.Open(account);
        con.Begin();
        foreach (var (guid, item, slot) in rows)
            PlayerRows.AddItem(con, guid, item, slot, null, []);
        con.Commit();
    }

    string Slots(long account = ME)
    {
        using var con = state.Store.Open(account);
        return Rows(con, "guid >= 900 AND item_id IN (720, 812, 813)");
    }

    [Fact]
    public void TestABuiltAmmunitionOfACombinationGunCopiesTheListOfItsSiblingAndNoOtherAmmunitionGetsOne()
    {
        var s = Make();
        Eq("[8, 9, 10]", s.ItemInfo(Slug)!["allowedCombinationSlots"]);
        foreach (var id in s.ItemInfo(Drilling)!["fitItems"]!.AsArray().Select(i => Py.L(i)))
        {
            var slots = s.ItemInfo(id)!["allowedCombinationSlots"]!.AsArray().Select(i => Py.L(i)).ToList();
            Assert.NotEmpty(slots);
            Assert.All(slots, id == Round ? n => Assert.InRange(n, 40, 42) : n => Assert.InRange(n, 8, 10));
        }
        Eq("[]", s.ItemInfo(830)!["allowedCombinationSlots"]);
    }

    [Fact]
    public void TestWithoutSubCategoriesNoSiblingIsGuessedAndTheListStaysEmpty()
    {
        Eq("[]", Make(subcategories: false).ItemInfo(Slug)!["allowedCombinationSlots"]);  // the install-only catalogue has none: the round listed first must not lend its slots
    }

    [Fact]
    public void TestARestoreLeavesEachAmmunitionInItsBarrelsSlotsAndLodgesTheOthers()
    {
        Make();
        // the Drilling (1) in slot 2; the slug (2) and the round (3) each in the other barrel's slot, the slug (4) and the round (5) in their own
        var zip = TestZip.Own().Replace("Inventory_dict.json", """
            {"720": [{"id": 1, "slot": 2, "units": null, "metadata": {}, "location": null}],
             "812": [{"id": 2, "slot": 40, "units": null, "metadata": {}, "location": null}, {"id": 4, "slot": 8, "units": null, "metadata": {}, "location": null}],
             "813": [{"id": 3, "slot": 8, "units": null, "metadata": {}, "location": null}, {"id": 5, "slot": 40, "units": null, "metadata": {}, "location": null}]}
            """);
        Restorer.Import(state, zip.Write(tmp), null, tmp);
        using var con = state.Store.Open(1001);
        Assert.Equal("1:2 2:0 3:0 4:8 5:40", Rows(con, "guid <= 5"));
        Assert.Empty(state.Misfits(con));
    }

    [Fact]
    public void TestANewAccountAndAResetToTheStartKitKeepWrongBarrelAmmunitionInTheLodge()
    {
        var connect = CONNECT;
        connect["inventory"] = new JsonObject
        {
            ["items"] = new JsonArray(new[] { (Drilling, 2), (Slug, 40), (Round, 8) }.Select((k, i) => (JsonNode?)O($$"""{"item_id": {{k.Item1}}, "slot": {{k.Item2}}, "guid": "{{900 + i}}", "metadata": {}, "units": null}""")).ToArray()),
            ["infos"] = new JsonArray(), ["active_services"] = new JsonObject(),
        };
        Make(connect);
        state.CreateAccount(8, "other");
        Assert.Equal("900:2 901:0 902:0", Slots(8));
        using var con = state.Store.Open(8);
        con.Begin();
        con.Exec("UPDATE items SET slot = CASE guid WHEN 901 THEN 40 ELSE 8 END WHERE account_id = $a AND guid IN (901, 902)");
        state.ResetToStart(con, 8, "other", keepWallet: false);
        con.Commit();
        Assert.Equal("900:2 901:0 902:0", Slots(8));
    }

    [Fact]
    public void TestAnInventorySaveParksAnAmmunitionPutInTheWrongBarrelWhicheverMovesFirst()
    {
        Make();
        Give(ME, (901, Drilling, 0), (902, Slug, 0), (903, Round, 0));
        state.MoveMultiple2Reply(ME, Form(JsonNode.Parse("""[{"item_guid": 902, "slot_id": 40}, {"item_guid": 903, "slot_id": 8}, {"item_guid": 901, "slot_id": 2}]""")!));  // the weapon moves last
        Assert.Equal("901:2 902:0 903:0", Slots());
        state.MoveMultiple2Reply(ME, Form(JsonNode.Parse("""[{"item_guid": 902, "slot_id": 8}, {"item_guid": 903, "slot_id": 40}]""")!));
        Assert.Equal("901:2 902:8 903:40", Slots());
    }

    [Fact]
    public void TestAHeartbeatMoveParksAnAmmunitionPutInTheWrongBarrel()
    {
        Make();
        Give(ME, (901, Drilling, 2), (902, Slug, 0), (903, Round, 0));
        Hb(O("""{"event": 8, "item": "902", "slot": 40}"""), O("""{"event": 8, "item": "903", "slot": 8}"""));
        Assert.Equal("901:2 902:0 903:0", Slots());
    }

    [Theory]
    [InlineData("""{"slot_id": 8, "item_id": 813}""", """{"slot_id": 40, "item_id": 812}""", "902:0 903:0")]  // the round in the shell slot, the slug in the rifle slot
    [InlineData("""{"slot_id": 8, "item_id": 812}""", """{"slot_id": 40, "item_id": 813}""", "902:8 903:40")]
    public void TestALoadoutPutsAnAmmunitionOnlyInItsBarrelsSlot(string first, string second, string expected)
    {
        Make();
        Give(ME, (901, Drilling, 0), (902, Slug, 0), (903, Round, 0));
        Launch($"[{first}, {second}, {{\"slot_id\": 2, \"item_id\": 720}}]");
        Assert.Equal(expected, Slots().Replace("901:2 ", ""));
    }

    [Fact]
    public void TestALoadoutJudgesAnAmmunitionAgainstTheWeaponReallyPlacedInItsSlot()
    {
        Make();
        Give(ME, (901, Drilling, 0), (902, Slug, 0));
        // a second weapon the account lacks is named for slot 2 after the Drilling, which stays the placed one
        Launch("""[{"slot_id": 40, "item_id": 812}, {"slot_id": 2, "item_id": 720}, {"slot_id": 2, "item_id": 721}]""");
        Assert.Equal("901:2 902:0", Slots());
    }

    void Launch(string entries)
    {
        long id;
        using (var con = state.Store.Open(ME))
        {
            con.Exec("INSERT INTO loadouts (account_id, name, color, entries) VALUES ($a, 'mine', 0, ?)", entries);
            id = (long)con.Scalar("SELECT MAX(id) FROM loadouts WHERE account_id = $a")!;
        }
        state.NoteLaunch(ME, Encoding.ASCII.GetBytes($"start=100&reserve=2&loadout_id={id}"));
    }
}
