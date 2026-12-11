using System.Diagnostics;
using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>#1725: the game's netlogs move from the exe folder's root into <c>logs\</c>, the newest 50 stay; the readers look at both places.</summary>
public sealed class NetLogTests : IDisposable
{
    readonly TempDir tmp = new("netlog-");
    string Root => tmp.Path;
    string Logs => Path.Combine(Root, "logs");

    public void Dispose() => tmp.Dispose();

    string Make(string folder, string name, TimeSpan age, string text = "x")
    {
        var path = Path.Combine(folder, name);
        Files.Write(path, text);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
        return path;
    }

    [Fact]
    public void SettledNetlogsMoveAndOnlyNetlogsAreTouched()
    {
        var old = Make(Root, "a_20261201_1200.netlog", TimeSpan.FromHours(2));
        var other = new[] { "debug.log", "console.log", "cef.log", "a.netlog.bak" }.Select(n => Make(Root, n, TimeSpan.FromDays(9))).ToArray();

        GameLog.Tidy(Root);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(Path.Combine(Logs, "a_20261201_1200.netlog")));
        Assert.All(other, f => Assert.True(File.Exists(f), f));
    }

    [Fact]
    public void AnOpenOrFreshNetlogStaysForTheNextPass()
    {
        var open = Make(Root, "open.netlog", TimeSpan.FromHours(1));
        var fresh = Make(Root, "fresh.netlog", TimeSpan.FromSeconds(10));
        using (new FileStream(open, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            GameLog.Tidy(Root);
        Assert.True(File.Exists(open));
        Assert.True(File.Exists(fresh));
        Assert.False(Directory.Exists(Logs));

        Assert.True(GameLog.Tidy(Root)); // closed now: the next pass takes it; the fresh one is still fresh, so the root is not clear
        Assert.True(File.Exists(Path.Combine(Logs, "open.netlog")));
        Assert.True(File.Exists(fresh));
    }

    [Fact]
    public void OnlyTheNewest50AreKeptInLogsAndNothingElseIsDeleted()
    {
        Directory.CreateDirectory(Logs);
        for (var i = 0; i < 53; i++) Make(Logs, $"{i}.netlog", TimeSpan.FromHours(100 - i)); // 0 is the oldest
        var keep = Make(Logs, "notes.txt", TimeSpan.FromDays(365));
        Make(Root, "new.netlog", TimeSpan.FromHours(1)); // 54 in all: the 4 oldest go

        GameLog.Tidy(Root);

        var left = Directory.GetFiles(Logs, "*.netlog").Select(Path.GetFileName).ToList();
        Assert.Equal(GameLog.Keep, left.Count);
        Assert.Contains("new.netlog", left);
        Assert.DoesNotContain("0.netlog", left);
        Assert.DoesNotContain("3.netlog", left);
        Assert.Contains("4.netlog", left);
        Assert.True(File.Exists(keep));
    }

    [Fact]
    public void TidyWithNoFolderOrNoNetlogsDoesNothing()
    {
        GameLog.Tidy(Path.Combine(Root, "gone"));
        GameLog.Tidy(Root);
        Assert.False(Directory.Exists(Logs));
    }

    [Fact]
    public void TheNewestNetlogIsReadFromTheRootOrFromLogs()
    {
        var session = "Log initialized at local time\nCGameStateInit::OnEnter()\n";
        var connect = "V1 -> POST https://host/api/connect\nV1 <- 200: https://host/api/connect | body: {}\n";
        var since = DateTimeOffset.UtcNow.AddMinutes(-30);
        // the newest is in logs\: the root has an older one
        Make(Root, "old.netlog", TimeSpan.FromMinutes(20), session);
        Make(Logs, "new.netlog", TimeSpan.FromMinutes(5), session + connect);
        Assert.Equal((true, 200), GameLog.Connect(Root, since));
        // the newest is in the root (the current run's): the one in logs\ is older
        Make(Root, "now.netlog", TimeSpan.FromMinutes(1), session + "CGameStateRun::OnEnter()\nWM_CLOSE\n");
        Assert.Equal((false, (int?)null), GameLog.Connect(Root, since));
        Assert.True(GameLog.QuitCleanly(Root, since));
        Assert.Equal(["now.netlog", "new.netlog", "old.netlog"], GameLog.NetLogs(Root).Select(f => f.Name));
    }

    // a listed file the tidy has moved since is found at the other place; one name counts once, the newer file
    [Fact]
    public void AMovedNetlogIsFoundAtItsOtherPlaceAndANameCountsOnce()
    {
        var inRoot = new FileInfo(Path.Combine(Root, "a.netlog"));
        Assert.Equal(Path.Combine(Root, "logs", "a.netlog"), GameLog.Alternate(Root, inRoot));
        Assert.Equal(Path.Combine(Root, "a.netlog"), GameLog.Alternate(Root, new FileInfo(Path.Combine(Root, "logs", "a.netlog"))));

        Make(Logs, "same.netlog", TimeSpan.FromHours(3), "archived");
        Make(Root, "same.netlog", TimeSpan.FromHours(1), "root");
        var one = Assert.Single(GameLog.NetLogs(Root));
        Assert.Equal(Root, one.DirectoryName);
    }
}
