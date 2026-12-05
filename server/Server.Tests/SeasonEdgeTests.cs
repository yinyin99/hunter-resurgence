using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>What the boards and the application reply do with a harvest page or a body that is not what the game wrote, and what the event tools say when no event runs.</summary>
public class SeasonEdgeTests : SeasonTestBase
{
    [Fact]
    public void AHarvestWhosePageHasNoTimeIsLeftOffTheBoardsAndTheLogSaysWhy()
    {
        state.CreateAccount(30, "thirty");
        using var con = state.Store.Open(30);
        con.Exec("INSERT INTO kills (account_id, kill_id, individual, species, harvest) VALUES ($a, 1, 1, 1, '{}')");
        con.Exec("INSERT INTO harvests (account_id, kill_id, body, hidden) VALUES ($a, 1, ?, 0)", """{"score": 50, "species": 1, "timestamp": "not a time"}""");
        List<State.Cand>? found = null;
        var lines = ConsoleLines(() => found = State.Candidates(con, state.Store.Seasons()), mayBeEmpty: false);
        Assert.Empty(found!);
        Assert.Contains(lines, l => l.StartsWith("leaderboards: a kill is not counted: ", StringComparison.Ordinal));
    }

    [Fact]
    public void TheCurrentSeasonIsAddedToAnObjectReplyAndAnythingElseStaysAsItIs()
    {
        Assert.Equal("""{"a": 1, "season": 2}""", System.Text.Encoding.UTF8.GetString(state.WithSeason("""{"a": 1}"""u8.ToArray())));
        byte[] list = "[1, 2]"u8.ToArray(), text = "not json"u8.ToArray();
        Assert.Same(list, state.WithSeason(list));
        Assert.Same(text, state.WithSeason(text));
    }

    [Fact]
    public void WithoutARunningEventThereIsNoCampaignToShowOrToCheck()
    {
        Assert.Null(state.CampaignLines(recount: false));
        Assert.Null(state.PanelTimes(ME, 1));
        var output = new StringWriter();
        Assert.Equal(1, CampaignCheck.Run(state, 1, output));
        Assert.Equal("the event of settings.json has no campaign: nothing to check", output.ToString().Trim());
    }
}
