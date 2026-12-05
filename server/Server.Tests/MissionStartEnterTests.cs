using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>A `Start at <lodge>` objective is met by the hunt's start at the lodge and by entering the lodge in a hunt (#1380: a player who fast-travels to it), on invented missions and places.</summary>
public class MissionStartEnterTests : MissionTestBase
{
    const string Lodge = "TEST_RESERVE_LODGE", Pond = "TEST_RESERVE_TEST_POND";

    static string Travel(string start = "Start at Test Lodge.", string extra = "", string arrive = "the Test Pond") => $$"""
        {"missions": [{"id": 1, "title": "Travel", "dependencies": [], "rewards": [{"text": "10 gm$"}]{{extra}}, "objectives": [
          {"id": 0, "title": "{{start}}"}, {"id": 1, "title": "Then arrive at {{arrive}}"}, {"id": 2, "title": "At any point during the same hunt, harvest a Test Deer"}]}]}
        """;

    /// <summary>The hunt starts at the lodge Zürnhütte (103): the player fast-travels to the Test Lodge from there.</summary>
    void StartElsewhere() => state.NoteLaunch(ME, System.Text.Encoding.ASCII.GetBytes("start=103&reserve=2"));

    /// <summary>The objectives mission 1 holds, in the order they were finished.</summary>
    string Done(State? of = null) => string.Join(",", (Reply((of ?? state).MissionsReply(ME)!)["states"]!["1"]!["objectives"]?.AsArray() ?? []).Select(i => (long)i!));

    [Fact]
    public void TestEnteringTheLodgeInAHuntMeetsTheStartAndTheObjectivesAfterItCountFromThere()
    {
        state = New("enter-start.db", Travel());
        StartElsewhere();
        ActivateAll();
        Hb(Enter(Pond));
        Hb(Shot(1));  // before the lodge: the start is not met, so neither the ordered arrival nor `At any point during the same hunt` counts
        Assert.Equal("", Done());
        Hb(Enter(Lodge));
        Assert.Equal("0", Done());
        Hb(Enter(Pond));
        Assert.Equal("0,1", Done());
        Hb(Shot(2));
        Assert.Equal("1", Completed());
    }

    [Fact]
    public void TestAHuntStartedAtTheLodgeStillMeetsTheStart()
    {
        state = New("launch-start.db", Travel());
        ActivateAll();
        Launch();
        Assert.Equal("0", Done());
        Hb(Enter(Pond));
        Assert.Equal("0,1", Done());
    }

    [Fact]
    public void TestTheLodgeEnteredBeforeTheMissionWasActivatedMeetsNothing()
    {
        state = New("enter-before.db", Travel());
        StartElsewhere();
        Hb(Enter(Lodge));
        ActivateAll();
        Assert.Equal("", Done());
        Hb(Enter(Lodge));
        Assert.Equal("0", Done());
    }

    [Theory]
    [InlineData("Start at Test Lodge.", Lodge, "enter", true)]
    [InlineData("Start at Test Lodge.", Lodge, "leave", false)]  // a place left is no arrival
    [InlineData("Start at Test Lodge.", "TEST_RESERVE_ZUERNHUETTE", "enter", false)]  // another lodge
    [InlineData("Start at Zurnhutte in Test Reserve", "TEST_RESERVE_ZUERNHUETTE", "enter", true)]  // the title drops the umlaut, as for a hunt's start
    [InlineData("Start at Zélan's Cairn Lodge.", "TEST_RESERVE_CAIRN_2", "enter", false)]  // a point of interest the title names is no start: only a lodge is
    [InlineData("Start at Test Camp.", "TEST_RESERVE_CAMPSITE_1", "enter", false)]  // a campsite, no lodge
    public void TestOnlyTheLodgeTheTitleNamesIsAStartWhenEntered(string title, string place, string direction, bool met)
    {
        state = New($"which-{Math.Abs(HashCode.Combine(title, place, direction))}.db", Catalogue([title]));
        ActivateAll();
        Hb(Enter(place, direction));
        Assert.Equal(met ? "1" : "", Completed());
    }

    [Fact]
    public void TestASingleHuntMissionKeepsTheStartOfTheHuntItWasMetInAndForgetsItAtTheNextHunt()
    {
        state = New("single.db", Travel(extra: ", \"singleExpedition\": true"));
        StartElsewhere();
        ActivateAll();
        Hb(Enter(Lodge), Enter(Pond));
        Assert.Equal("0,1", Done());
        StartElsewhere();  // the next hunt: the progress is forgotten, and the lodge is to be entered again
        Assert.Equal("", Done());
        Hb(Enter(Pond));
        Assert.Equal("", Done());
        Hb(Enter(Lodge), Enter(Pond));
        Assert.Equal("0,1", Done());
    }

    [Fact]
    public void TestAMissionWhoseOnlyObjectiveIsTheStartIsCompletedAndPaidOnceByTheLodgeEntered()
    {
        state = New("pay.db", Catalogue(["Start at Test Lodge."]));
        ActivateAll();
        StartElsewhere();
        var before = Gm();
        Hb(Enter(Lodge));
        Assert.Equal(before + 10, Gm());
        Hb(Enter(Lodge));
        Assert.Equal(before + 10, Gm());  // the mission is completed once
    }

    /// <summary>Two stored places, entered in `order`, under a catalogue whose first objective starts at another lodge (what a version before #1380 judged them under: the lodge entered did not count), then read by the Test Lodge one.</summary>
    State StoredThenRead(string file, params string[] order)
    {
        state = New(file, Travel("Start at Zurnhutte in Test Reserve"));
        StartElsewhere();
        ActivateAll();
        foreach (var place in order)
            Hb(Enter(place));
        return New(file, Travel());
    }

    [Fact]
    public void TestTheStartsCheckFinishesAStartAndTheArrivalAfterItFromThePlacesStored()
    {
        var later = StoredThenRead("stored-after.db", Lodge, Pond);
        Assert.Equal("", Done());
        Assert.Equal(2, later.ConfirmMissions());
        Assert.Equal("0,1", Done(later));
        Assert.Equal(0, later.ConfirmMissions());
    }

    [Fact]
    public void TestTheStartsCheckCountsNoArrivalBeforeTheLodgeWasEntered()
    {
        var later = StoredThenRead("stored-before.db", Pond, Lodge);
        Assert.Equal(1, later.ConfirmMissions());  // the start only: the pond came first
        Assert.Equal("0", Done(later));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TestTheStartsCheckAfterALodgeWasEnteredCountsNothingMadeBeforeIt(bool single)
    {
        var extra = single ? ", \"singleExpedition\": true" : "";
        state = New($"held-{single}.db", Travel(extra: extra));
        StartElsewhere();
        ActivateAll();
        Hb(Enter(Pond));
        Hb(Shot(1));
        Hb(Enter(Lodge));
        Assert.Equal("0", Done());
        var later = New($"held-{single}.db", Travel(extra: extra));  // a later start: the check runs again
        Assert.Equal(0, later.ConfirmMissions());
        Assert.Equal("0", Done(later));
        Assert.Equal("", Completed(of: later));
    }

    [Fact]
    public void TestTheStartsCheckAfterAHuntStartedAtTheLodgeCountsTheWholeHuntEvenAfterALaterEnter()
    {
        state = New("held-hunt.db", Travel(arrive: "the Gully", extra: ", \"singleExpedition\": true"));  // the pond is no place this catalogue reads
        ActivateAll();
        Launch();  // the hunt starts at the lodge: the start is met then
        Hb(Enter(Pond));
        Hb(Enter(Lodge));  // the lodge entered after the pond: it must not floor the pond
        Assert.Equal("0", Done());
        var later = New("held-hunt.db", Travel(extra: ", \"singleExpedition\": true"));
        Assert.Equal(1, later.ConfirmMissions());
        Assert.Equal("0,1", Done(later));
    }

    [Fact]
    public void TestTheStartsCheckCountsAnObjectiveThatIsNotOrderedFromTheActivationWhateverTheLodge()
    {
        string Mission(string harvest) => $$"""
            {"missions": [{"id": 1, "title": "Travel", "dependencies": [], "rewards": [{"text": "10 gm$"}], "objectives": [
              {"id": 0, "title": "Start at Test Lodge."}, {"id": 1, "title": "{{harvest}}"}, {"id": 2, "title": "Then arrive at the Test Pond"}]}]}
            """;
        state = New("unordered.db", Mission("Then harvest a Test Deer"));
        StartElsewhere();
        ActivateAll();
        Hb(Shot(1));  // before the lodge: the ordered harvest waits for the start
        Hb(Enter(Lodge));
        Assert.Equal("0", Done());
        var later = New("unordered.db", Mission("Harvest a Test Deer"));  // a later version reads the harvest as not ordered: the shot counts, as live would
        Assert.Equal(1, later.ConfirmMissions());
        Assert.Equal("0,1", Done(later));
    }

    [Fact]
    public void TestTheStartsCheckCountsAnObjectiveThatWaitsForAnArrivalOnlyFromTheActivation()
    {
        string Mission(string harvest) => $$"""
            {"missions": [{"id": 1, "title": "Travel", "dependencies": [], "rewards": [{"text": "10 gm$"}], "objectives": [
              {"id": 0, "title": "Start at Test Lodge."}, {"id": 1, "title": "Arrive at the Test Pond"}, {"id": 2, "title": "After visiting the Test Pond, {{harvest}}"}]}]}
            """;
        state = New("visiting.db", Mission("harvest a Test Deer with the Test Shotgun"));
        StartElsewhere();
        ActivateAll();
        Hb(Enter(Pond));
        Hb(Shot(1));  // the carbine: not what the old title asked for; it waits for the pond, not for the start
        Hb(Enter(Lodge));
        Assert.Equal("1,0", Done());
        var later = New("visiting.db", Mission("harvest a Test Deer"));
        Assert.Equal(1, later.ConfirmMissions());
        Assert.Equal("1", Completed(of: later));  // the harvest before the lodge finishes the last objective
    }

    [Theory]
    [InlineData("tent", false)]
    [InlineData("tent", true)]
    [InlineData("host_tent", false)]
    public void TestTheStartsCheckTakesAHuntStartedFromATentForNoHuntStartedAtTheLodge(string column, bool single)
    {
        var extra = single ? ", \"singleExpedition\": true" : "";
        const string Meadow = "TEST_RESERVE_TENT_MEADOW";
        state = New($"tent-{column}-{single}.db", Travel("Start at Test Tent Meadow.", extra));
        ActivateAll();
        using (var con = state.Store.Open(ME))
        {
            con.Begin();  // a hunt from a tent is recorded at the reserve's first location (100 for reserve 2), here the lodge the title names
            con.Exec($"INSERT INTO expeditions (account_id, reserve, location_id, start_ts, first_event, {column}) VALUES ($a, 2, 100, 1, COALESCE((SELECT MAX(id) FROM events WHERE account_id = $a), 0), 1)");
            con.Commit();
        }
        Hb(Enter(Pond));
        Hb(Shot(1));
        Hb(Enter(Meadow));  // the player fast-travels to the lodge: the start is met here
        Assert.Equal("0", Done());
        var later = New($"tent-{column}-{single}.db", Travel("Start at Test Tent Meadow.", extra));
        Assert.Equal(0, later.ConfirmMissions());
        Assert.Equal("0", Done(later));
    }
}
