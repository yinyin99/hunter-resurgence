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
        cfg["donate_min_hours"] = 12;
        cfg["donate_btc"] = new string('b', 30);
        cfg["donate_kofi"] = "https://ko-fi.test/hunter";
        var s = new State(Path.Combine(tmp, "donate.db"), Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false);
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
}
