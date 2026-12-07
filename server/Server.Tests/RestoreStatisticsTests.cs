using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>`admin restore-stats` (#1511): the statistics row of an archive claim made before the restore read the profile reply's `stats`.</summary>
public class RestoreStatisticsTests : StateTestBase
{
    const long A = 8, NoStats = 9, Played = 10, OwnZip = 11;

    static readonly Facts Ranks = Facts.Parse("""
        {"format": 1, "ranks": {"cap": 1000, "rows": [
          {"id": 1, "title": "One", "category": "animal", "species": 1},
          {"id": 2, "title": "Rabbit", "category": "animal", "species": 17},
          {"id": 3, "title": "Five", "category": "weapon", "items": [5]}]}}
        """);

    /// <summary>What the final crawl saved of a player: the public profile with its `stats` (the shape of Statistics/total).</summary>
    const string Profile = """
        {"membership":"Hunter","handle":"sample","avatar":"https://site.example/a.png","online":false,
         "stats":{"duration":371470,"distance":237589,"data":{
           "collectables":{"1":{"collected":8,"max":"897.752","sum":"10956.099","max_id":0}},
           "weapon":{"5":{"10":{"distance":131980,"misses":14,"hits":56,"kills":50,"ethical_kills":49}}},
           "animal":{"1":{"ethical_kills":76,"tracks":112,"spots":146,"kills":76},"17":{"ethical_kills":5,"tracks":9,"spots":2,"kills":5}}}},
         "hostname":"sample","id":3001,"rank":119139,"hunterscore":351}
        """;

    const string ProfileWithoutStats = """{"membership":"Hunter","handle":"sample","avatar":"https://site.example/a.png","online":false,"hostname":"sample","id":3001,"rank":119139,"hunterscore":351}""";

    /// <summary>The ranks reply of the final crawl (<c>game_user_3001_ranks.json</c>): the base of the hunterscore of an account with no statistics row.</summary>
    const string ArchivedRanks = """[{"category_id": 1, "id": 1, "value": 1500}, {"category_id": 1, "id": 2, "value": 7}, {"category_id": 2, "id": 3, "value": 10}]""";

    const string MissingReport = "mode: public by handle\ncomplete: unknown\nmissing: 1\n  statistics (not in the zip)\n";

    State Online()
    {
        var connect = CONNECT;
        connect["achievements"] = JsonNode.Parse("""[{"id": 7, "category": 0, "group": 0, "title": "Spotter", "description": "Spot %d", "value": "animal.1.spots", "triggers": [10, 100, 1000]}]""");
        return new(Db, Py.DumpBytes(connect), BASE, ICON, APP, LOCALE, TEXTURES, offline: false, facts: Ranks);
    }

    /// <summary>An account as an archive claim made before the fix left it: its restore reported the statistics missing and the saved profile reply and ranks are in its extras.</summary>
    void Claimed(long account, string profile, string sha = "archive:3001", string mode = "public", string report = MissingReport)
    {
        state.CreateAccount(account, "acc" + account);
        using var con = state.Store.Open(account);
        con.Begin();
        PlayerRows.AddAudit(con, sha, mode, report);
        PlayerRows.SetExtra(con, "Public_user_getByHostname__hostname=sample.json", JsonNode.Parse(profile));
        PlayerRows.SetExtra(con, "game_user_3001_ranks.json", JsonNode.Parse(ArchivedRanks));
        con.Commit();
        state.UpdateHunterscore(con, account);
    }

    long Stored(long account) => state.Store.AccountJson(account)["hunterscore"] is { } h ? Py.L(h) : 0;

    bool HasStatistics(long account)
    {
        using var con = state.Store.Open(account);
        return con.Scalar("SELECT 1 FROM statistics WHERE account_id = $a") is not null;
    }

    static JsonObject Line(string line) => JsonNode.Parse(line)!.AsObject();

    [Fact]
    public void TestTheDryRunListsTheScoreAndAchievementChangesAndWritesNothing()
    {
        state = Online();
        Claimed(A, Profile);
        Assert.Equal(1017, Stored(A));  // the archived ranks base: 1500 capped to 1000, plus 7 and 10

        var lines = state.RestoreStatistics(false).ToList();
        Assert.Equal(2, lines.Count);
        var line = Line(lines[0]);
        Assert.Equal(("8", 1017, 130, 1, 2), ($"{line["account"]}", (int)line["hunterscoreBefore"]!, (int)line["hunterscoreAfter"]!, (int)line["achievementsChanged"]!, (int)line["thresholdsEarned"]!));  // 76 + 5 + 49; the 146 spots reach 10 and 100
        Assert.Equal("""{"accounts":1,"skipped":0,"applied":false}""", lines[1]);
        Assert.False(HasStatistics(A));
        Assert.Equal(1017, Stored(A));
    }

    [Fact]
    public void TestApplyWritesTheRowAndTheScoreAndASecondApplyChangesNothing()
    {
        state = Online();
        Claimed(A, Profile);
        var wallet = state.Wallet(A).ToJsonString();

        Assert.Equal("""{"accounts":1,"skipped":0,"applied":true}""", state.RestoreStatistics(true).Last());
        Assert.True(HasStatistics(A));
        Assert.Equal(130, Stored(A));
        using (var con = state.Store.Open(A))
        {
            var stats = (JsonObject)RestoredReads.StatisticsTotal(con);
            Assert.Equal((237589.0, 371470.0, 146.0), (Py.D(stats["distance"]), Py.D(stats["duration"]), Py.D(stats["data"]!["animal"]!["1"]!["spots"])));
            Assert.Equal(2, ((JsonObject)JsonNode.Parse((string)con.Scalar("SELECT triggers FROM achievements WHERE account_id = $a AND id = 7")!)!).Count);
        }
        Assert.Equal(wallet, state.Wallet(A).ToJsonString());  // not restored again

        Assert.Equal(["""{"accounts":0,"skipped":0,"applied":true}"""], state.RestoreStatistics(true).ToList());
        Assert.Equal(["""{"accounts":0,"skipped":0,"applied":false}"""], state.RestoreStatistics(false).ToList());
        Assert.Equal(130, Stored(A));
    }

    [Fact]
    public void TestOnlyAnArchiveClaimThatLackedStatisticsAndKeptTheProfileReplyWithStatsIsWritten()
    {
        state = Online();
        Claimed(NoStats, ProfileWithoutStats);  // a profile-only player: nothing to restore, counted and not listed
        Claimed(Played, Profile, report: "mode: public by handle\nmissing: 0\n");  // its restore had the statistics
        Claimed(OwnZip, Profile, sha: new string('a', 64), mode: "my-account");  // a restored backup zip, not an archive claim
        Claimed(A, Profile);

        var lines = state.RestoreStatistics(true).ToList();
        Assert.Equal(2, lines.Count);
        Assert.Equal(A, (long)Line(lines[0])["account"]!);
        Assert.Equal("""{"accounts":1,"skipped":1,"applied":true}""", lines[1]);
        Assert.Equal([true, false, false, false], [HasStatistics(A), HasStatistics(NoStats), HasStatistics(Played), HasStatistics(OwnZip)]);

        Assert.Equal(["""{"accounts":0,"skipped":0,"applied":true}"""], state.RestoreStatistics(true, A).ToList());  // one account: it has its row now
    }
}
