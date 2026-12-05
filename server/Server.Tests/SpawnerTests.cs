using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

public class SpawnerTests : StateTestBase
{
    // reserve 2 (client reserve id 1): population 101 = mule_deer; license 2 (absent) for mule_deer (1) and wolf (36)
    const string RESERVE = """
        {"populations": [{"key": "k", "index": 101, "animal": "mule_deer", "density_map": "mule_deer", "endangered": false,
           "reserve": 2, "random_groups": null,
           "groups": [{"pos_x": 0, "pos_z": 0, "radius": 0, "males": 8, "females": 8, "enabled": null, "feature": -1}]}],
         "species_ammo": []}
        """;

    // antler collectables 2000 + the animal's catalogue id: whitetail deer (0) and mule deer (1), plus one that is no antler
    const string Antlers = """
        [{"id": 2000, "define": "ANTLER_WHITETAIL_DEER", "extra": {"count_per_area": 75}},
         {"id": 2001, "define": "ANTLER_MULE_DEER", "extra": {"count_per_area": 75}},
         {"id": 5, "define": "OTHER", "extra": {"count_per_area": 9}}]
        """;

    public SpawnerTests()
    {
        var connect = CONNECT;
        connect["spawn"] = new JsonArray();
        connect["spawn_licenses"] = new JsonArray(Enumerable.Range(0, 59).Select(i => (JsonNode?)(i is 1 or 36 ? 2 : 1)).ToArray());
        connect["collectables"] = JsonNode.Parse(Antlers);
        state = new State(Db, Py.DumpBytes(connect), BASE, ICON, APP, LOCALE, TEXTURES,
                          reserveConnects: new() { [2] = Encoding.ASCII.GetBytes(RESERVE) });
        state.NoteLaunch(ME, "start=100&loctype=LODGE&reserve=2"u8.ToArray());
    }

    static Spawner.Request Req(string animal = "mule_deer", int males = 3, bool dormant = false) =>
        new(2, animal, males, 0, -7200, 1200, 15, 120, 120, false, dormant);

    JsonObject Connect() => (JsonObject)Reply(state.ConnectReply(ME));

    [Fact]
    public void AddedGroupChangesOnlyPopulationsAndLicenses()
    {
        var before = Connect();
        var entry = state.Spawns.Add(Req());
        var after = Connect();
        var (pops, lic) = (after["populations"]!.DeepClone(), after["spawn_licenses"]!.DeepClone());
        foreach (var r in new[] { before, after })
        {
            r.Remove("populations");
            r.Remove("spawn_licenses");
        }
        Eq(before, after);
        var groups = pops[0]!["groups"]!.AsArray();
        Assert.Equal(2, groups.Count);  // the original record 0 stays first, ours is record 1
        Eq("""{"pos_x": -7200, "pos_z": 1200, "radius": 15, "males": 3, "females": 0, "wounded": 0, "enabled": 1, "feature": -1, "min_weight": 120, "max_weight": 120}""", groups[1]);
        Eq("1", lic[1]);
        Eq("2", lic[36]);
        var applied = Assert.Single(state.Spawns.AppliedOf(ME));
        Assert.Equal(new Spawner.Applied(entry.Id, 101, 1), applied);
    }

    [Fact]
    public void NewSpeciesGetsARowWithADummyRecordZero()
    {
        state.Spawns.Add(Req("wolf", 2) with { MinWeight = null, MaxWeight = null, X = null, Z = null });
        var reply = Connect();
        var row = reply["populations"]!.AsArray().Single(p => (string?)p!["animal"] == "wolf")!;
        Eq("180", row["index"]);
        Eq("2", row["reserve"]);
        var groups = row["groups"]!.AsArray();
        Eq("[0, 0]", T(groups[0]!["males"], groups[0]!["females"]));
        Eq(T(reply["expedition"]!["x"], reply["expedition"]!["z"], 2, 0), T(groups[1]!["pos_x"], groups[1]!["pos_z"], groups[1]!["males"], groups[1]!["females"]));  // the start
        Assert.Null(groups[1]!["min_weight"]);
        Eq("1", reply["spawn_licenses"]![36]);
        Assert.Equal(1, state.Spawns.AppliedOf(ME).Single().Group);
    }

    [Fact]
    public void ASpeciesTheReserveLacksPlacesNoShedsOfItsAntler()
    {
        // whitetail deer is not on the reserve: the game has no map of it there and crashes placing its sheds
        state.Spawns.Add(Req("deer"));
        var expected = JsonNode.Parse(Antlers)!;
        expected[0]!["extra"]!["count_per_area"] = 0;
        Eq(expected, Connect()["collectables"]);
    }

    [Fact]
    public void ANativeSpeciesAndOneWithoutAnAntlerLeaveTheCollectablesAndNoSpawnLeavesTheReplyAlone()
    {
        var before = state.ConnectReply(ME);
        state.Spawns.Add(Req());  // mule deer has its row
        state.Spawns.Add(Req("wolf"));  // new row, no antler collectable
        Eq(Antlers, Connect()["collectables"]);
        state.Spawns.Remove(null);
        Assert.Equal(before, state.ConnectReply(ME));  // the same bytes
    }

    [Fact]
    public void OtherReservesAndRemovedEntriesAreNotApplied()
    {
        state.Spawns.Add(Req() with { Reserve = 3 });
        var gone = state.Spawns.Add(Req());
        Assert.Equal(1, state.Spawns.Remove(gone.Id));
        Assert.Single(Connect()["populations"]!.AsArray()[0]!["groups"]!.AsArray());
        Assert.Empty(state.Spawns.AppliedOf(ME));
        Assert.Equal(1, state.Spawns.Remove(null));
    }

    [Fact]
    public void DormantGroupSleepsAndWakeQueuesUpdate5()
    {
        state.Spawns.Add(Req(dormant: true));
        var groups = Connect()["populations"]![0]!["groups"]!.AsArray();
        Eq("0", groups[1]!["enabled"]);
        var a = state.Spawns.AppliedOf(ME).Single();
        state.WakeGroup(ME, a.PopulationId, a.Group);
        var update = Hb().Single(u => Py.Eq(u!["update"], 5))!;
        Eq("""{"update": 5, "population_id": 101, "group": 1}""", update);
    }

    [Fact]
    public void AWakeGoesToTheHostOfTheAccountsGameAndToTheAccountAloneWithoutOne()
    {
        const long B = 8;
        var connect = CONNECT;
        connect["spawn"] = new JsonArray();
        state = new State(Db, Py.DumpBytes(connect), BASE, ICON, APP, LOCALE, TEXTURES, reserveConnects: new() { [2] = Encoding.ASCII.GetBytes(RESERVE) }, offline: false);
        state.CreateAccount(B, "second");
        JsonNode? Woken(long account) => Reply(state.HeartbeatReply(account, Events()))["updates"]!.AsArray().SingleOrDefault(u => Py.Eq(u!["update"], 5));
        state.WakeGroup(B, 101, 1);  // no game: the account's own
        Eq("""{"update": 5, "population_id": 101, "group": 1}""", Woken(B)!);
        Assert.Null(Woken(ME));
        state.HostGame(ME, "host-session", "start=100&loctype=LODGE&reserve=2&time=540&loadout_id=0&name=Camp"u8.ToArray());
        state.ConnectReply(ME, "host-session", "203.0.113.1");
        state.HeartbeatReply(ME, Events(O("""{"event": 29, "port": 32303, "guid": "9007199254740993", "color": "c73378"}""")));
        var (error, session) = state.JoinGame(B, Encoding.UTF8.GetBytes($"start=100&loctype=LODGE&network_id={(long)Reply(state.NetworkListReply())[0]!["id"]!}&loadout_id=0"));
        Assert.Null(error);
        state.ConnectReply(B, session, "203.0.113.2");
        state.WakeGroup(B, 101, 1);  // a guest's game builds the group active and ignores the update: the host's game wakes it
        Eq("""{"update": 5, "population_id": 101, "group": 1}""", Woken(ME)!);
        Assert.Null(Woken(B));
        state.Disconnect(ME, "{}"u8.ToArray());  // the host leaves: the game ends for the guest, and a wake for the guest is its own again
        state.WakeGroup(B, 101, 1);
        Eq("""{"update": 5, "population_id": 101, "group": 1}""", Woken(B)!);
        Assert.Null(Woken(ME));
    }

    [Fact]
    public void AnotherPlayersConnectKeepsTheListOfTheFirst()
    {
        var sp = new Spawner(Path.Combine(tmp, "v.json"));
        var mine = sp.Add(Req());
        var reply = O("""{"populations": [{"index": 101, "animal": "mule_deer", "reserve": 2, "groups": []}], "spawn_licenses": []}""");
        sp.Apply(ME, reply, 2);
        sp.Apply(8, O("""{"populations": [], "spawn_licenses": []}"""), 3);  // a connect of another player, on another reserve
        Assert.Equal([new Spawner.Applied(mine.Id, 101, 1)], sp.AppliedOf(ME));
        Assert.Empty(sp.AppliedOf(8));
    }

    [Fact]
    public void ValidationNamesTheBadFields()
    {
        Assert.Empty(Spawner.Validate(Req()));
        Assert.Contains("animal", Spawner.Validate(Req("mule")).Keys);
        Assert.Contains("reserve", Spawner.Validate(Req() with { Reserve = 0 }).Keys);
        Assert.Contains("males", Spawner.Validate(Req(males: 0)).Keys);
        Assert.Contains("males", Spawner.Validate(Req(males: 201)).Keys);
        Assert.Contains("minWeight", Spawner.Validate(Req() with { MinWeight = 130 }).Keys);  // min > max
        Assert.Contains("minWeight", Spawner.Validate(Req() with { MinWeight = null }).Keys);  // one side only: the client ignores it
        Assert.Contains("x", Spawner.Validate(Req() with { X = 0, Z = 0 }).Keys);
        Assert.Contains("x", Spawner.Validate(Req() with { X = 20000 }).Keys);
        Assert.Contains("radius", Spawner.Validate(Req() with { Radius = 500 }).Keys);
    }

    [Fact]
    public void AnimalsBeyondAReservesTwentyFreeSlotsAreSkipped()
    {
        Assert.True(Spawner.Animals.Length >= 21);
        var sp = new Spawner(Path.Combine(tmp, "s.json"));
        foreach (var a in Spawner.Animals.Take(21)) sp.Add(Req(a));
        var reply = O("""{"populations": [], "spawn_licenses": [], "expedition": {"x": 1, "z": 1}}""");
        sp.Apply(ME, reply, 2);
        var pops = reply["populations"]!.AsArray();
        Assert.Equal(Enumerable.Range(180, 20).Select(i => (long)i), pops.Select(p => Py.L(p!["index"])));
        Assert.Equal(20, sp.AppliedOf(ME).Count);
    }

    [Fact]
    public void IdsRestartAfterTheLastOneAndRemoveCountsWhatWent()
    {
        var sp = new Spawner(Path.Combine(tmp, "t.json"));
        Assert.Empty(sp.List());
        sp.Add(Req());
        sp.Add(Req());
        Assert.Equal(1, sp.Remove(1));
        Assert.Equal(3, sp.Add(Req()).Id);
        Assert.Equal(0, sp.Remove(99));
    }

    [Fact]
    public void ADirectLaunchAppliesTheMostCommonReserveAndPadsLicenses()
    {
        var sp = new Spawner(Path.Combine(tmp, "u.json"));
        var mine = sp.Add(Req(Spawner.Animals[1]));
        sp.Add(Req(Spawner.Animals[1]) with { Reserve = 3 });
        var reply = O($$"""
            {"populations": [{"index": 101, "animal": "{{Spawner.Animals[1]}}", "reserve": 2, "groups": []},
                             {"index": 102, "animal": "x", "reserve": 2, "groups": []},
                             {"index": 201, "animal": "y", "reserve": 3, "groups": []},
                             {"index": -1, "animal": "z", "reserve": -1, "groups": []}],
             "spawn_licenses": []}
            """);
        sp.Apply(ME, reply, null);
        Assert.Equal([new Spawner.Applied(mine.Id, 101, 1)], sp.AppliedOf(ME));  // record 0 never forms a group: a 0 / 0 dummy comes first
        var groups = reply["populations"]![0]!["groups"]!.AsArray();
        Eq("[0, 0]", T(groups[0]!["males"], groups[0]!["females"]));
        Eq("3", groups[1]!["males"]);
        Eq("[2, 1]", reply["spawn_licenses"]);
    }
}
