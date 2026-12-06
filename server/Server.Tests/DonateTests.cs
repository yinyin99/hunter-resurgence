using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>`GET /account/donate`: the settings of the Donate page and the player's time played on this server, not the restored time.</summary>
public class DonateTests : StateTestBase
{
    static JsonObject WebCfg() => new(Replay.HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));

    [Fact]
    public async Task TestItGivesTheSettingsAndTheSecondsPlayedHereAndRefusesASignedOutVisitor()
    {
        var cfg = WebCfg();
        cfg["donate_min_hours"] = 12L;  // the settings file stores a long
        cfg["donate_btc"] = new string('b', 30);
        cfg["donate_kofi"] = "https://ko-fi.test/hunter";
        var s = new State(Path.Combine(tmp, "donate.db"), Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false) { Donation = Donate.Of(cfg) };
        using (var con = s.Store.Open(ME)) PlayerRows.SetStatistics(con, O("{}"), 0, 100 * 3600, null, null);  // restored: not counted
        HuntHere(s, ME, 11 * 3600 + 59 * 60);
        await using var server = await Loopback.StartAsync(new Replay.Game(new Replay.HarTable(), cfg, s, tmp), tmp);
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={s.Store.CreateWebSession(ME, TimeSpan.FromHours(1))}");

        Assert.Equal(401, (await server.SendAsync("GET", "web.test", "/account/donate", [])).Status);
        var read = await server.SendAsync("GET", "web.test", "/account/donate", [cookie]);
        Assert.Equal(200, read.Status);
        var reply = JsonNode.Parse(read.Body)!;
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

    /// <summary>A hunt of `seconds` that started after the opening day, the playtime of this server: closed, or open (so far) with `open`.</summary>
    static void HuntHere(State s, long account, long seconds, bool open = false)
    {
        var start = State.DefaultPlaytimeSince + 1000;
        using var con = s.Store.Open(account);
        con.Insert("INSERT INTO expeditions (account_id, reserve, start_ts, end_ts, last_seen) VALUES ($a, 2, ?, ?, ?)", start, open ? null : start + seconds, start + seconds);
    }

    [Fact]
    public async Task TestTheSecondsAreTheHuntsHereWhateverWasRestored()
    {
        var cfg = WebCfg();
        cfg["donate_min_hours"] = 12L;
        cfg["donate_btc"] = new string('b', 30);
        var s = new State(Path.Combine(tmp, "here.db"), Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false) { Donation = Donate.Of(cfg) };
        using (var con = s.Store.Open(ME)) PlayerRows.SetStatistics(con, O("{}"), 0, 100 * 3600, null, null);
        HuntHere(s, ME, 12 * 3600);
        HuntHere(s, ME, 1800, open: true);  // an open hunt counts so far
        await using var server = await Loopback.StartAsync(new Replay.Game(new Replay.HarTable(), cfg, s, tmp), tmp);

        var cookie = ("Cookie", $"{SignIn.SessionCookie}={s.Store.CreateWebSession(ME, TimeSpan.FromHours(1))}");
        Assert.Equal(12L * 3600 + 1800, (long)JsonNode.Parse((await server.SendAsync("GET", "web.test", "/account/donate", [cookie])).Body)!["seconds"]!);
        Assert.Equal(0, s.HuntSecondsHereOf(ME + 1000));  // an account with nothing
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
        HuntHere(s, ME, 12 * 3600);  // 12 h here: the reply still reads 0 while the page is off
        await using var server = await Loopback.StartAsync(new Replay.Game(new Replay.HarTable(), cfg, s, tmp), tmp);
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={s.Store.CreateWebSession(ME, TimeSpan.FromHours(1))}");

        var reply = JsonNode.Parse((await server.SendAsync("GET", "web.test", "/account/donate", [cookie])).Body)!;
        Assert.Equal((minHours, 0L), ((long)reply["minHours"]!, (long)reply["seconds"]!));
    }
}
