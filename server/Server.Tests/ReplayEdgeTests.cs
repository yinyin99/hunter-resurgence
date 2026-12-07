using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>What the server reads from the operator's settings and files on the edges: a mirror file found under its host only.</summary>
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
