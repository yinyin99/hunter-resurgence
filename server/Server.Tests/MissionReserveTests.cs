using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>A harvest, a spot or a clue objective counts only in the reserves its mission lists (#975), on an invented catalogue: a hunt in another reserve does not meet it, one in a listed reserve does.</summary>
public class MissionReserveTests : MissionTestBase
{
    static JsonNode[] EventOf(string kind) => kind switch
    {
        "clue" => Clue(1, 2),
        "spot" => Spot(1),
        _ => Shot(1),
    };

    [Theory]
    [InlineData("clue", "At any point during the same hunt, ID any clue from a Test Deer", 3, false)]
    [InlineData("clue", "At any point during the same hunt, ID any clue from a Test Deer", 2, true)]
    [InlineData("harvest", "At any point during the same hunt, harvest a Test Deer", 3, false)]
    [InlineData("harvest", "At any point during the same hunt, harvest a Test Deer", 2, true)]
    [InlineData("spot", "At any point during the same hunt, spot a Test Deer", 3, false)]
    [InlineData("spot", "At any point during the same hunt, spot a Test Deer", 2, true)]
    [InlineData("clue", "ID any clue from a Test Deer", 3, false)]
    public void TestAnObjectiveWithNoReserveOfItsOwnIsMetOnlyInTheMissionsReserve(string kind, string title, int reserve, bool met)
    {
        state = New($"one-{kind}-{reserve}.db", Catalogue([title], ", \"reserves\": [2]"));
        ActivateAll();
        Launch(reserve);
        Hb(EventOf(kind));
        Assert.Equal(met ? "1" : "", Completed());
    }

    [Theory]
    [InlineData("clue", "ID any clue from a Test Deer", 2, true)]
    [InlineData("clue", "ID any clue from a Test Deer", 3, true)]
    [InlineData("harvest", "Harvest a Test Deer", 3, true)]
    [InlineData("spot", "Spot a Test Deer", 2, true)]
    [InlineData("spot", "Spot a Test Deer", 4, false)]
    public void TestAMissionOfSeveralReservesIsMetInEachOfThem(string kind, string title, int reserve, bool met)
    {
        state = New($"many-{kind}-{reserve}.db", Catalogue([title], ", \"reserves\": [2, 3]"));
        ActivateAll();
        Launch(reserve);
        Hb(EventOf(kind));
        Assert.Equal(met ? "1" : "", Completed());
    }

    [Fact]
    public void TestAMissionThatListsNoReserveIsMetInAny()
    {
        state = New("none.db", Catalogue(["Harvest a Test Deer"]));
        ActivateAll();
        Launch(3);
        Hb(Shot(1));
        Assert.Equal("1", Completed());
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(2, true)]
    public void TestAnOverriddenRuleThatStatesNoReserveKeepsTheMissionsReserves(int reserve, bool met)
    {
        state = New($"override-{reserve}.db", Catalogue(["Harvest a Test Deer with a Test Carbine"], ", \"reserves\": [2]"), rules: Rules(("1/0", "harvest; species: Test Deer")));
        ActivateAll();
        Launch(reserve);
        Hb(Shot(1));
        Assert.Equal(met ? "1" : "", Completed());
    }

    [Theory]
    [InlineData(2, true)]  // the title's own reserve, not one of the mission's
    [InlineData(3, false)]  // the mission's reserve does not count beside it
    public void TestATitleThatNamesAReserveOutsideTheMissionsIsMetInThatReserveOnly(int reserve, bool met)
    {
        state = New($"named-{reserve}.db", Catalogue(["Harvest a Test Deer in Test Reserve"], ", \"reserves\": [3]"));
        ActivateAll();
        Launch(reserve);
        Hb(Shot(1));
        Assert.Equal(met ? "1" : "", Completed());
    }

    [Theory]
    [InlineData(2, true)]  // the entry's own reserve
    [InlineData(3, false)]  // the mission's, which the entry replaced
    public void TestAnOverriddenRuleThatStatesAReserveCountsInThatReserveOnly(int reserve, bool met)
    {
        state = New($"override-own-{reserve}.db", Catalogue(["Harvest a Test Deer with a Test Carbine"], ", \"reserves\": [3]"), rules: Rules(("1/0", "harvest; species: Test Deer; reserve: Test Reserve")));
        ActivateAll();
        Launch(reserve);
        Hb(Shot(1));
        Assert.Equal(met ? "1" : "", Completed());
    }

    [Fact]
    public void TestAHuntWithNoRecordedReserveMeetsNoObjectiveOfAMissionThatListsReserves()
    {
        state = New("no-hunt.db", Catalogue(["Harvest a Test Deer", "Spot a Test Deer"], ", \"reserves\": [2]"));
        ActivateAll();  // no launch: the connect opens a hunt with no reserve, the events happen in it
        state.ConnectReply(ME);
        using (var con = state.Store.Open(ME))
            Assert.Equal(1L, con.Scalar("SELECT COUNT(*) FROM expeditions WHERE account_id = $a AND end_ts IS NULL AND reserve IS NULL"));
        Hb(Shot(1));
        Hb(Spot(2));
        Assert.Equal("", Completed());
    }

    [Fact]
    public void TestTheRulesPrintListsTheAddedReserveOnceAndATitlesOwnReserveInsteadOfIt()
    {
        var lines = New("print.db", Catalogue(["Harvest a Test Deer in Test Reserve", "Harvest a Test Deer"], ", \"reserves\": [3]")).MissionCoverage(rules: true).Where(l => l.StartsWith("mission ")).ToList();
        Assert.EndsWith("reserve: Test Reserve", lines.Single(l => l.StartsWith("mission 1 objective 0")));  // the title's, once: not the mission's (reserve 3) beside it
        Assert.Contains("reserve: reserve 3", lines.Single(l => l.StartsWith("mission 2 objective 0")));  // the catalogue names no reserve 3
    }
}
