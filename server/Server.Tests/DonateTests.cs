using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>`GET /account/donate`: the settings of the Donate page and the player's time played, the profile's own figure.</summary>
public class DonateTests : StateTestBase
{
    static JsonObject WebCfg() => new(Replay.HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));

    [Fact]
    public async Task TestItGivesTheSettingsAndTheSecondsTheProfileShowsAndRefusesASignedOutVisitor()
    {
        var cfg = WebCfg();
        cfg["donate_min_hours"] = 12L;  // the settings file stores a long
        cfg["donate_btc"] = new string('b', 30);
        cfg["donate_kofi"] = "https://ko-fi.test/hunter";
        var s = new State(Path.Combine(tmp, "donate.db"), Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false) { Donation = Donate.Of(cfg) };
        using (var con = s.Store.Open(ME)) PlayerRows.SetStatistics(con, O("{}"), 0, 11 * 3600 + 59 * 60, null, null);
        await using var server = await Loopback.StartAsync(new Replay.Game(new Replay.HarTable(), cfg, s, tmp), tmp);
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={s.Store.CreateWebSession(ME, TimeSpan.FromHours(1))}");

        Assert.Equal(401, (await server.SendAsync("GET", "web.test", "/account/donate", [])).Status);
        var read = await server.SendAsync("GET", "web.test", "/account/donate", [cookie]);
        Assert.Equal(200, read.Status);
        var reply = JsonNode.Parse(read.Body)!;
        Assert.Equal((int)s.StatisticsPage(ME)["huntSeconds"]!, (long)reply["seconds"]!);  // the hours the profile shows
        Assert.Equal((12L, 43140L, new string('b', 30), null, null, null, "https://ko-fi.test/hunter"),
                     ((long)reply["minHours"]!, (long)reply["seconds"]!, (string?)reply["btc"], (string?)reply["eth"], (string?)reply["sol"], (string?)reply["ltc"], (string?)reply["kofi"]));
    }

    [Fact]
    public async Task TestWithoutTheSettingTheThresholdIs12Hours()
    {
        var s = new State(Path.Combine(tmp, "default.db"), Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false);
        await using var server = await Loopback.StartAsync(new Replay.Game(new Replay.HarTable(), WebCfg(), s, tmp), tmp);
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={s.Store.CreateWebSession(ME, TimeSpan.FromHours(1))}");

        var reply = JsonNode.Parse((await server.SendAsync("GET", "web.test", "/account/donate", [cookie])).Body)!;
        Assert.Equal((12L, null), ((long)reply["minHours"]!, (string?)reply["btc"]));
    }

    // the cheap sum is the figure the statistics tab shows: the restored duration plus every stored hunt, the open one so far, and a hunt that cannot be read as JSON counts 0
    [Fact]
    public void TestTheHoursAreTheStatisticsTabsHuntSecondsWithoutBuildingThem()
    {
        var s = new State(Path.Combine(tmp, "hours.db"), Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false);
        using (var con = s.Store.Open(ME))
        {
            PlayerRows.SetStatistics(con, O("{}"), 0, 5000, null, null);
            foreach (var stats in new[]
            {
                """{"duration": 3600, "distance": 0, "data": {"animal": {}, "weapon": {}, "collectables": {}}}""",
                """{"duration": 1800.5, "open": 1, "distance": 0, "data": {"animal": {}, "weapon": {}, "collectables": {}}}""",
            })
                con.Insert("INSERT INTO expeditions (account_id, reserve, start_ts, end_ts, last_seen, stats) VALUES ($a, 2, 1, 2, 2, ?)", stats);
            con.Insert("INSERT INTO expeditions (account_id, reserve, start_ts, end_ts, last_seen, stats) VALUES ($a, 2, 1, 2, 2, ?)", "not json");
            con.Insert("INSERT INTO expeditions (account_id, reserve, start_ts, end_ts, last_seen) VALUES ($a, 2, 1, 2, 2)");
        }

        Assert.Equal(5000 + 3600 + 1800, s.HuntSecondsTotal(ME));
        Assert.Equal(s.HuntSecondsTotal(ME), (long)(int)s.StatisticsPage(ME)["huntSeconds"]!);
        Assert.Equal(0, s.HuntSecondsTotal(ME + 1000));  // an account with nothing
    }

    // off (0 hours) or no way set: the page is off whatever the player has played, so the reply does not read the hours
    [Theory]
    [InlineData(0, "bc1q" + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData(12, null)]
    public async Task TestWhileOffTheSecondsAreNotRead(int minHours, string? btc)
    {
        var cfg = WebCfg();
        cfg["donate_min_hours"] = (long)minHours;
        if (btc is not null) cfg["donate_btc"] = btc;
        var s = new State(Path.Combine(tmp, "off.db"), Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false) { Donation = Donate.Of(cfg) };
        using (var con = s.Store.Open(ME)) PlayerRows.SetStatistics(con, O("{}"), 0, 100 * 3600, null, null);
        await using var server = await Loopback.StartAsync(new Replay.Game(new Replay.HarTable(), cfg, s, tmp), tmp);
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={s.Store.CreateWebSession(ME, TimeSpan.FromHours(1))}");

        var reply = JsonNode.Parse((await server.SendAsync("GET", "web.test", "/account/donate", [cookie])).Body)!;
        Assert.Equal((minHours, 0L), ((long)reply["minHours"]!, (long)reply["seconds"]!));
    }
}
