using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The start's recount and missions check run again only when something they read changed (#1308), and the marker is written only after they ran to the end.</summary>
public class StartPassesTests : MissionTestBase
{
    [Fact]
    public void TestThePassesRunAgainWhenTheRulesFileOrTheReadingOfTheCatalogueChangedAndNotOtherwise()
    {
        var rules = Path.Combine(tmp, "mission_rules.json");
        File.WriteAllText(rules, "{}");
        state = New("stamp.db", Catalogue(["Harvest a Test Deer"]));
        var stamp = StartPasses.Stamp(state, rules);
        Assert.False(StartPasses.Done(tmp, stamp));  // no start has run them yet

        StartPasses.Run(state, tmp, stamp);

        Assert.True(StartPasses.Done(tmp, stamp));
        Assert.Equal(stamp, StartPasses.Stamp(New("stamp-again.db", Catalogue(["Harvest a Test Deer"])), rules));  // the same inputs on another start
        File.WriteAllText(rules, "{ }");
        Assert.NotEqual(stamp, StartPasses.Stamp(state, rules));  // the operator's file changed
        Assert.False(StartPasses.Done(tmp, StartPasses.Stamp(state, rules)));
        File.WriteAllText(rules, "{}");
        Assert.NotEqual(stamp, StartPasses.Stamp(New("stamp-read.db", Catalogue(["Zork a Test Deer"])), rules));  // an objective is read differently
    }

    [Fact]
    public void TestTheRecountFixesAStoredHunterscoreAndTheMarkerComesAfterIt()
    {
        state = New("stamp-score.db", Catalogue(["Harvest a Test Deer"]));
        const long other = 4242;  // the recorded account (ME) keeps the recorded score: another account's is counted
        state.CreateAccount(other, "Other", "76561190000004242");
        using (var con = state.Store.Open())
        {
            con.Begin();
            con.Exec("UPDATE accounts SET account = json_set(account, '$.hunterscore', 12345) WHERE id = ?", other);
            con.Commit();
        }
        double Score()
        {
            using var con = state.Store.Open();
            return Convert.ToDouble(con.Scalar("SELECT json_extract(account, '$.hunterscore') FROM accounts WHERE id = ?", other));
        }
        Assert.Equal(12345, Score());
        var stamp = StartPasses.Stamp(state, null);

        StartPasses.Run(state, tmp, stamp);

        Assert.Equal(0, Score());  // no hunt: nothing counted
        Assert.True(StartPasses.Done(tmp, stamp));
    }
}
