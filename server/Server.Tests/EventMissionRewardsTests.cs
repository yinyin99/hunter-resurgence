using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The items and the trophy of an event's personal mission (#1356): given with the gm$ and em$, once, grouped in every list, the subscription left out under `unlimited_ammo`, and the catch-up for completions before.</summary>
public class EventMissionRewardsTests : StateTestBase
{
    // the reward texts of the original's mission 1201 (21 lines), here with a one-objective mission; 9001 the subscription, 9002 First Aid Kit, 9003 Camping Supplies, 9004 Scent Eliminator Mini, 9005 Wind Indicator, 9006 Face Paint
    static readonly string Rewards = "[" + string.Join(", ", new[] { "15000 gm$", "450 em$" }.Concat(Enumerable.Repeat("First Aid Kit", 6)).Concat(Enumerable.Repeat("Unlimited Ammo Subscription", 5))
        .Concat(Enumerable.Repeat("Camping Supplies", 3)).Concat(Enumerable.Repeat("Face Paint", 2)).Concat(["Scent Eliminator Mini", "Wind Indicator", "Halloween 2026 Mission"]).Select(t => $$"""{"text": "{{t}}"}""")) + "]";

    const string FactsJson = """{"format": 1, "events": {"halloween_2026": {"title": "Halloween 2026", "missions": [1201], "items": [], "community": [], "mission_trophy": "Halloween 2026 Mission"}}}""";

    State New(bool unlimitedAmmo, string? file = null)
    {
        var app = APP;
        foreach (var (id, name) in new[] { (9001, "Unlimited Ammo Subscription"), (9002, "First Aid Kit"), (9003, "Camping Supplies"), (9004, "Scent Eliminator Mini"), (9005, "Wind Indicator"), (9006, "Face Paint"), (9007, "Test Scope") })
            app["items"]!.AsArray().Add(O($$$"""{"id": {{{id}}}, "name": "{{{name}}}", "inventory": {"weight": 0, "capacity": 0, "slots": []}, "fit": {}}"""));
        app["missions"] = JsonNode.Parse($$"""
            [{"id": 1201, "title": "Progressive Pursuits", "dependencies": [], "rewards": {{Rewards}}, "objectives": [{"id": 0, "title": "Harvest a Test Deer"}]},
             {"id": 11, "title": "Regular", "dependencies": [], "rewards": [{"text": "10 gm$"}, {"text": "Test Scope"}], "objectives": [{"id": 0, "title": "Harvest a Test Deer"}]}]
            """);
        return state = new State(Path.Combine(tmp, file ?? $"{unlimitedAmmo}.db"), Py.DumpBytes(CONNECT), BASE, ICON, app, LOCALE, TEXTURES, offline: false, facts: Facts.Parse(FactsJson)) { UnlimitedAmmo = unlimitedAmmo };
    }

    static JsonNode[] Kill(int individual) => AccountIsolationTests.Harvest(individual, 72270);

    Dictionary<long, long> Owned(long account = ME)
    {
        using var con = state.Store.Open(account);
        return con.Rows("SELECT item_id, COUNT(*) FROM items WHERE account_id = $a AND item_id >= 9000 GROUP BY item_id").ToDictionary(r => (long)r[0], r => (long)r[1]);
    }

    List<JsonNode> Trophies(long account = ME)
    {
        using var con = state.Store.Open(account);
        return [.. con.Rows("SELECT node FROM trophies WHERE account_id = $a AND source = '/v1/Trophy/list'").Select(r => JsonNode.Parse((string)r[0])!)];
    }

    double Gm() => state.Wallet(ME)["gm"]!.GetValue<double>();
    double Em() => state.Wallet(ME)["em"]!.GetValue<double>();

    /// <summary>The event mission 1201 completed by one harvest.</summary>
    void Complete(long id = 1201)
    {
        Assert.True(state.MissionCall(ME, "activate", System.Text.Encoding.ASCII.GetBytes($"mission_id={id}")));
        Hb(Kill(71 + (int)id));
    }

    [Fact]
    public void TestCompletingTheEventMissionGivesItsItemsAndTrophyOnceWithTheMoney()
    {
        New(unlimitedAmmo: true);
        var (gm, em) = (Gm(), Em());
        Complete();
        Assert.True(Gm() >= gm + 15000);
        Assert.Equal(em + 450, Em());
        Assert.Equal(new Dictionary<long, long> { [9002] = 6, [9003] = 3, [9004] = 1, [9005] = 1, [9006] = 2 }, Owned());  // no subscription: every player has unlimited ammunition
        var trophy = Assert.Single(Trophies());
        Eq("""["Halloween 2026 Mission", null, 1]""", T(trophy["name"], trophy["competition_id"], trophy["id"]));
        Assert.EndsWith("/content/trophies/halloween_2026_mission.png", (string)trophy["image"]!);
        Assert.Null(trophy["trophy_id"]);
        Assert.True((long)trophy["ts"]! > 0);
        Hb(Kill(90));  // a heartbeat after the completion: nothing more
        Assert.Equal(6, Owned()[9002]);
        Assert.Single(Trophies());
        Assert.Equal(em + 450, Em());
    }

    [Fact]
    public void TestAMissionOpenedAgainGivesItsItemsAndTrophyNoMore()
    {
        New(unlimitedAmmo: true);
        Complete();
        using (var con = state.Store.Open(ME))
            con.Exec("UPDATE missions SET state = 2, objectives = '[]', since = (SELECT MAX(id) FROM events WHERE account_id = $a), seen = (SELECT MAX(id) FROM events WHERE account_id = $a) WHERE account_id = $a AND mission_id = 1201");
        var em = Em();
        Hb(Kill(91));
        Assert.Equal(em + 450, Em());  // the money is paid at every completion (an operator's reset says so)
        Assert.Equal(new Dictionary<long, long> { [9002] = 6, [9003] = 3, [9004] = 1, [9005] = 1, [9006] = 2 }, Owned());
        Assert.Single(Trophies());
    }

    [Fact]
    public void TestTheSubscriptionIsGivenAndShownOnlyWithoutUnlimitedAmmo()
    {
        New(unlimitedAmmo: false);
        Complete();
        Assert.Equal(5, Owned()[9001]);
        Assert.Equal("15000 gm$, 450 em$, 6× First Aid Kit, 5× Unlimited Ammo Subscription, 3× Camping Supplies, 2× Face Paint, Scent Eliminator Mini, Wind Indicator, Halloween 2026 Mission", Reward(1201));
    }

    [Fact]
    public void TestARegularMissionsItemsAreNotGiven()
    {
        New(unlimitedAmmo: true);
        Complete(11);
        Assert.Empty(Owned());
        Assert.Empty(Trophies());
    }

    [Fact]
    public void TestTheMissionsPageAndThePanelListOneGroupedRowPerReward()
    {
        New(unlimitedAmmo: true);
        Assert.Equal("15000 gm$, 450 em$, 6× First Aid Kit, 3× Camping Supplies, 2× Face Paint, Scent Eliminator Mini, Wind Indicator, Halloween 2026 Mission", Reward(1201));
        Assert.Equal("10 gm$, Test Scope", Reward(11));
    }

    string Reward(long mission) => (string)state.WebMissions(ME)!["missions"]!.AsArray().Single(m => (long)m!["id"]! == mission)!["reward"]!;

    [Fact]
    public void TestTheCatchUpGivesACompletedMissionItsMissingRewardsOnce()
    {
        New(unlimitedAmmo: true);
        state.CreateAccount(8, "second");
        state.CreateAccount(9, "restored");
        state.CreateAccount(10, "open");
        foreach (var (account, kept, done) in new[] { (8L, "[]", 3), (9L, "*", 3), (10L, "[]", 2) })
        {
            using var con = state.Store.Open(account);
            con.Begin();
            con.Exec("INSERT INTO missions (account_id, mission_id, state, objectives, since, seen, kept) VALUES ($a, 1201, ?, '[]', 0, 0, ?)", done, kept);
            con.Commit();
        }
        Complete();  // ME completes after the change: already recorded
        var lines = state.MissionRewardsCatchUp(false);
        Assert.Equal(2, lines.Count);
        Assert.StartsWith("8 second: mission 1201: would give 6× First Aid Kit, 3× Camping Supplies, 2× Face Paint, Scent Eliminator Mini, Wind Indicator, Halloween 2026 Mission", lines[0]);
        Assert.Empty(Owned(8));  // a dry run writes nothing
        state.MissionRewardsCatchUp(true);
        Assert.Equal(new Dictionary<long, long> { [9002] = 6, [9003] = 3, [9004] = 1, [9005] = 1, [9006] = 2 }, Owned(8));
        Assert.Equal("Halloween 2026 Mission", (string)Assert.Single(Trophies(8))["name"]!);
        Assert.Empty(Owned(9));  // a restored completion is the original's
        Assert.Empty(Owned(10));  // not completed
        Assert.Equal(6, Owned()[9002]);  // ME was not given again
        Assert.Single(Trophies());
        Assert.StartsWith("gave the items and trophy of completed event missions to 0 mission rows", state.MissionRewardsCatchUp(true)[^1]);  // a second run gives nothing
        Assert.Equal(6, Owned(8)[9002]);
    }
}
