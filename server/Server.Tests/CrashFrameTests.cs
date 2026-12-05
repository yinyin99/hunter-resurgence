using System.Text;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>A frame of a crash report that names no image the report lists is kept as the report names it, the file name of its module or package, else its address, else a question mark.</summary>
public class CrashFrameTests : StateTestBase
{
    static readonly string Address = string.Concat("0", "x", "10");  // as the reports write an address

    [Fact]
    public void AFrameOfNoKnownImageIsNamedByItsModulePackageOrAddress()
    {
        state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false);
        state.CreateAccount(8, "player");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var item = $$$"""
            {"event_id": "e0000099", "level": "error", "timestamp": {{{now}}}, "user": {"id": "8"},
             "exception": {"values": [{"type": "T", "value": "v", "stacktrace": {"frames": [{"module": "C:\\lib\\mod.dll"}, {"package": "pkg.name"}, {"instruction_addr": "{{{Address}}}"}, {}]}}]}}
            """.ReplaceLineEndings("");
        var body = Encoding.UTF8.GetBytes($"{{\"event_id\":\"aaaaaaaa-0000-0000-0000-000000000000\"}}\n{{\"type\":\"event\",\"length\":{Encoding.UTF8.GetByteCount(item)}}}\n{item}\n");
        Assert.Equal(1, CrashReports.Keep(state.Store, body, now));
        var report = Assert.Single(CrashReports.Recent(state.Store, 8, now - 60));
        Assert.Equal(["?", Address, "pkg.name", "mod.dll"], report.Frames);  // the crashing frame (the last one the report lists) first
        Assert.Null(report.Module);
    }
}
