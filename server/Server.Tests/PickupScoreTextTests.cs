using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The text of update 7, which the in-game page shows as is: the unit of each kind of pickup.</summary>
public class PickupScoreTextTests : StateTestBase
{
    public PickupScoreTextTests()
    {
        var kinds = new[] { "MUSHROOM", "FEATHER", "ARTIFACT", "RECENT_FOSSIL", "OLD_FOSSIL", "EASTER_EGG", "PUMPKIN", "SKULL", "PRESENT", "SOMETHING_ELSE" };
        state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES)
        {
            Collectables = kinds.Select((cat, i) => (Id: 40L + i, Def: O($$$"""{"id": {{{40 + i}}}, "cat": "{{{cat}}}", "score": {"min": 10, "max": 10}}"""))).ToDictionary(x => x.Id, x => x.Def),
        };
    }

    [Theory]
    [InlineData(40, "10g / 0.35oz")]
    [InlineData(41, "10mm / 0.39in")]
    [InlineData(42, "10y")]
    [InlineData(43, "10y")]
    [InlineData(44, "10m.y")]
    [InlineData(45, "10 points")]
    [InlineData(46, "10 points")]
    [InlineData(47, "10 points")]
    [InlineData(48, "10 points")]
    [InlineData(49, "10")]
    public void EachKindOfPickupIsScoredInItsOwnUnit(long type, string text)
    {
        var (score, shown) = state.PickupScore(O($$"""{"event": 24, "type": {{type}}, "collectable_id": 1, "scale": 50}"""), antler: false);
        Assert.Equal((10.0, text), (score, shown));
    }

    [Fact]
    public void OnePointIsSingular()
    {
        var one = new State(Path.Combine(tmp, "one.db"), Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES)
        {
            Collectables = new Dictionary<long, System.Text.Json.Nodes.JsonObject> { [60] = O("""{"id": 60, "cat": "EASTER_EGG", "score": {"min": 1, "max": 1}}""") },
        };
        Assert.Equal("1 point", one.PickupScore(O("""{"event": 24, "type": 60, "collectable_id": 2, "scale": 0}"""), antler: false).Text);
    }

    [Fact]
    public void AHeartbeatWithAPositionBeforeAnyHuntStartsNoHuntAndMeasuresNoWalk()
    {
        var reply = Reply(state.HeartbeatReply(ME, """{"events": [], "xpos": 10, "ypos": 1, "zpos": 20, "pose": 0, "time_of_day": 600}"""u8.ToArray()));
        Assert.Equal(0, (int)reply["err"]!);
        using var con = state.Store.Open(ME);
        Assert.Equal(0L, con.Scalar("SELECT COUNT(*) FROM expeditions WHERE account_id = $a AND walked IS NOT NULL"));
    }
}
