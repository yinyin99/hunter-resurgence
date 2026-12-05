using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>What the server reads from the operator's settings and recordings when it starts, on the edges: the hosts it redirects, whose connect was recorded, a community server with no install to start accounts from.</summary>
public class ReplayEdgeTests : IDisposable
{
    readonly string tmp = Directory.CreateTempSubdirectory("replayedge").FullName;

    public void Dispose() => DeleteDir(tmp);

    JsonObject Cfg(Action<JsonObject>? change = null)
    {
        var cfg = new JsonObject(Replay.HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));
        cfg["install_dir"] = Path.Combine(tmp, "no-install");
        change?.Invoke(cfg);
        return cfg;
    }

    [Fact]
    public void TheRedirectedHostsAreEveryHostTheClientAsksForOnceInLowerCaseAndTheWebsiteWithAndWithoutWww()
    {
        var cfg = Cfg(c =>
        {
            c["web_host"] = "www.Web.Test";
            c["api_host"] = "API.test";
            c["apiv2_host"] = "api.TEST";  // the same host spelled another way
        });
        var hosts = Replay.RedirectedHosts(cfg);
        Assert.Equal(hosts.Count, hosts.Distinct().Count());
        Assert.All(hosts, h => Assert.Equal(h.ToLowerInvariant(), h));
        Assert.Contains("web.test", hosts);  // the page without www is redirected too
        Assert.Contains("www.web.test", hosts);
        Assert.Single(hosts, h => h == "api.test");
    }

    [Fact]
    public void TheRecordedPlayersAccountIsTheOneOfTheRecordedConnectAndNoneWithoutAnAccount()
    {
        var table = new Replay.HarTable();
        table.Entries[new("POST", "gameserver.test", Replay.CONNECT, null)] = new Replay.Hit(2, "", 200, [], Py.DumpBytes(CONNECT));
        Assert.Equal(ME, Replay.RecordedAccount(Cfg(), table));
        table.Entries[new("POST", "gameserver.test", Replay.CONNECT, null)] = new Replay.Hit(2, "", 200, [], """{"err": 0}"""u8.ToArray());
        Assert.Null(Replay.RecordedAccount(Cfg(), table));
    }

    [Fact]
    public void ACommunityServerWithARecordedConnectButNoInstallToStartAccountsFromIsRefused()
    {
        var table = new Replay.HarTable();
        table.Entries[new("POST", "gameserver.test", Replay.CONNECT, null)] = new Replay.Hit(2, "", 200, [], Py.DumpBytes(CONNECT));
        var e = Assert.Throws<InvalidOperationException>(() => Replay.LoadState(Cfg(c => c["offline_mode"] = false), table, tmp));
        Assert.Contains("a community server needs the install's connect sample", e.Message);
    }

    [Fact]
    public void AMirrorFileIsFoundUnderItsHostAndNeverOutsideItOrForAPathNoFileSystemTakes()
    {
        var file = Path.Combine(tmp, "mirror", "web.test", "a", "b.png");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "x");
        Assert.Equal(file, Replay.MirrorPath(Path.Combine(tmp, "mirror"), "web.test", "/a/b.png"));
        Assert.Null(Replay.MirrorPath(Path.Combine(tmp, "mirror"), "web.test", "/a/missing.png"));
        Assert.Null(Replay.MirrorPath(Path.Combine(tmp, "mirror"), "web.test", "/../../outside.png"));
        Assert.Null(Replay.MirrorPath(Path.Combine(tmp, "mirror"), "web.test", "/a/b%00.png"));  // a NUL in the unescaped path
    }
}
