using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>#1680: on a combination gun (the Drilling, 720) the slot's barrel decides which ammunition fits: the shells (810, 811 and the built 812, one sub-category) go in 8 to 10, the rifle round (813, its own
/// sub-category) in 40 to 42. The sample defines 810, 811 and 813 with their lists, 812 is built from the catalogue; 830 is an ammunition no combination gun takes.</summary>
public class CombinationSlotsTests : StateTestBase
{
    const long Drilling = 720, Slug = 812, Round = 813;

    static JsonObject Catalogue()
    {
        var app = APP;
        foreach (var (id, cat, subcat, fit) in new (long, int, int, string)[]
                 {
                     (Drilling, 1, 10, """{"3": [{"id": 810}, {"id": 811}, {"id": 812}, {"id": 813}]}"""),
                     (810, 3, 30, "{}"), (811, 3, 30, "{}"), (812, 3, 30, "{}"), (813, 3, 31, "{}"), (830, 3, 32, "{}"),
                 })
            app["items"]!.AsArray().Add(O($$"""
                {"id": {{id}}, "name": "Test Item {{id}}", "description": "", "define": "TEST_ITEM_{{id}}", "type": {{cat}}, "group": 1, "cat": {{cat}}, "client_type": 1, "image": "x", "variationname": null,
                 "units": null, "fit": {{fit}}, "inventory": {"slots": [0, 1, 2, 3, 4, 8, 9, 10, 40, 41, 42], "capacity": 0, "weight": 1},
                 "price": 5, "silver_price": 100, "notbuyable": 0, "ownMultiple": true, "subcat": {"id": {{subcat}}}, "hidden": 0}
                """));
        return app;
    }

    State Make() => state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, Catalogue(), LOCALE, TEXTURES, offline: false, sampleInfos: new JsonArray(
        O("""{"item_id": 720, "usesCombinationSlots": true, "fitItems": [], "allowedCombinationSlots": []}"""),
        O("""{"item_id": 810, "fitItems": [720], "allowedCombinationSlots": [8, 9, 10]}"""),
        O("""{"item_id": 811, "fitItems": [720], "allowedCombinationSlots": [8, 9, 10]}"""),
        O("""{"item_id": 813, "fitItems": [720], "allowedCombinationSlots": [40, 41, 42]}""")));

    static string Rows(Db con, string where) => string.Join(" ", con.Rows($"SELECT guid, slot FROM items WHERE account_id = $a AND {where} ORDER BY guid").Select(r => $"{r[0]}:{r[1]}"));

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

    [Theory]
    [InlineData("""{"slot_id": 8, "item_id": 813}""", """{"slot_id": 40, "item_id": 812}""", "902:0 903:0")]  // the round in the shell slot, the slug in the rifle slot
    [InlineData("""{"slot_id": 8, "item_id": 812}""", """{"slot_id": 40, "item_id": 813}""", "902:8 903:40")]
    public void TestALoadoutPutsAnAmmunitionOnlyInItsBarrelsSlot(string first, string second, string expected)
    {
        Make();
        using (var con = state.Store.Open(ME))
        {
            con.Begin();
            foreach (var (guid, item) in new[] { (901L, Drilling), (902, Slug), (903, Round) })
                PlayerRows.AddItem(con, guid, item, 0, null, []);
            con.Exec("INSERT INTO loadouts (account_id, name, color, entries) VALUES ($a, 'mine', 0, ?)", $"[{first}, {second}, {{\"slot_id\": 2, \"item_id\": 720}}]");
            con.Commit();
        }
        long id;
        using (var con = state.Store.Open(ME))
            id = (long)con.Scalar("SELECT MAX(id) FROM loadouts WHERE account_id = $a")!;
        state.NoteLaunch(ME, Encoding.ASCII.GetBytes($"start=100&reserve=2&loadout_id={id}"));
        using var check = state.Store.Open(ME);
        Assert.Equal(expected, Rows(check, "guid IN (902, 903)"));
    }
}
