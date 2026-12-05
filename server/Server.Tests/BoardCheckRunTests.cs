using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>`admin boards-check` over a copy of a database, and who a species or minigame board shows to whom beyond its top 100.</summary>
public class BoardCheckRunTests : SeasonTestBase
{
    [Fact]
    public void TheCheckOfACopyWhoseBoardsAgreeSaysSoAndTimesEveryBoardQuery()
    {
        Scene();
        Assert.NotNull(state.Store.StartSeason(Second + 100));  // two seasons: the Hall of Fame of the one before is timed too
        Harvest(22, 5, Deer, "75", Second + 101, cm: 20000);
        var copy = state.Store.Backup();
        var output = new StringWriter();
        Assert.Equal(0, BoardCheck.Run(copy, -1, output));
        var text = output.ToString();
        Assert.Contains("(recorded player's account: none)", text);
        Assert.Contains("rebuild of one account's rows: ", text);
        Assert.Contains("Hall of Fame of season ", text);
        Assert.Contains(" differ", text);
        Assert.Matches(@"\d+ rows before, (\d+) in bests, 0 differ", text);
        Assert.DoesNotContain("only ", text);
    }

    [Fact]
    public void ARowMissingFromTheTableIsListedAndTheCheckFails()
    {
        Scene();
        var copy = state.Store.Backup();
        using (var con = new Store(copy).Open())
            con.Exec("DELETE FROM bests WHERE account_id = 22");
        var output = new StringWriter();
        Assert.Equal(1, BoardCheck.Run(copy, state.LocalAccount, output));
        var lines = output.ToString().Split('\n', StringSplitOptions.TrimEntries);
        Assert.Contains("(recorded player's account: left out)", lines[0]);
        Assert.Contains(lines, l => l.StartsWith("only before: score ", StringComparison.Ordinal) && l.Contains(" charlie ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.EndsWith(" differ", StringComparison.Ordinal) && !l.EndsWith(" 0 differ", StringComparison.Ordinal));
    }

    [Fact]
    public void ABoardShowsAPlayerBeyondItsTop100OnlyWithinTheWindowAroundTheCallersPlace()
    {
        using var con = state.Store.Open();
        for (var i = 1; i <= 130; i++)  // account 1000 + i holds the score i on the Deer board of the season: place 131 - i
        {
            state.CreateAccount(1000 + i, "h" + i);
            con.Exec("INSERT INTO bests (account_id, season, species, kind, value, kill, ts, weapon, animal) VALUES (?, 2, ?, 0, ?, ?, ?, NULL, 0)", 1000 + i, Deer, i, i, Second + i);
        }
        Assert.True(state.Boards.Shows(1010, 1030));  // place 121 sees place 101: 20 away
        Assert.True(state.Boards.Shows(1010, 1130));  // the top
        Assert.False(state.Boards.Shows(1130, 1030));  // place 1 sees place 101 only if within 50
        Assert.False(state.Boards.Shows(1010, 99999));  // on no board
    }

    [Fact]
    public void AMinigameBoardShowsAPlayerOfItsTop100ToACallerOnTheOtherBoardsToo()
    {
        for (var i = 1; i <= 120; i++)  // all at hunterscore 0, so place i of the hunterscore board; g<i> scores i at Lane Bandit: place 121 - i
        {
            state.CreateAccount(1000 + i, "g" + i);
            using var con = state.Store.Open(1000 + i);
            PlayerRows.SetStatistics(con, new System.Text.Json.Nodes.JsonObject(), 0, 0, null, i);
        }
        Assert.False(state.CanSee(1005, 99999));
        Assert.True(state.CanSee(1005, 1105));  // past the top and the window of the hunterscore board (place 105), place 16 at Lane Bandit
    }
}
