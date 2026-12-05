using System.Diagnostics;
using Resurgence.Launcher;
using Resurgence.Services;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The clean-up's look at running programs (<see cref="Cleanup.Running"/>, <see cref="Cleanup.Stop"/>) and the first start's service (<see cref="LauncherCleanup"/>) with stand-in processes named like the old programs.
/// One at a time: the names are the old programs' own, and the look-up is by name.</summary>
[Collection("ProcessState")]
public sealed class CleanupProcessTests : IDisposable
{
    readonly TempDir tmp = new("cleanupproc-");
    readonly List<ProbeProcess> probes = [];
    readonly List<Process> started = [];

    string Self => Path.Combine(tmp.Path, "app", "resurgence-launcher.exe");

    ProbeProcess Probe(string name, params string[] folder) { var p = new ProbeProcess(name, Path.Combine([tmp.Path, .. folder])); probes.Add(p); return p; }

    Process Start(ProbeProcess p) { var proc = p.Start(); started.Add(proc); return proc; }

    public void Dispose()
    {
        foreach (var p in probes) p.Dispose();
        foreach (var p in started) p.Dispose();
        tmp.Dispose();
    }

    static bool Gone(Process p) { p.WaitForExit(5000); return p.HasExited; }

    [Fact]
    public void RunningFindsAnOldPlayExeBesideItsSettingsAndALauncherOutsideThisInstallButNotThisInstall()
    {
        var play = Probe("play", "old", "play-win-x64");
        Files.Touch(Path.Combine(tmp.Path, "old", "play-win-x64", "settings.json"));
        var unpacked = Probe("resurgence-launcher", "unpacked");
        var own = Probe("resurgence-launcher", "app");
        Start(play); Start(unpacked); Start(own);

        var running = Cleanup.Running(Self);

        Assert.Contains(play.Exe, running);
        Assert.Contains(unpacked.Exe, running);
        Assert.DoesNotContain(own.Exe, running);
    }

    [Fact]
    public void StoppingEndsOnlyTheListedProgramsCaseInsensitivelyAndOneAlreadyGoneIsNoError()
    {
        var play = Probe("play", "old");
        var launcher = Probe("resurgence-launcher", "unpacked");
        var listed = Start(play);
        var left = Start(launcher);

        Cleanup.Stop([play.Exe.ToUpperInvariant(), Path.Combine(tmp.Path, "never-started", "play.exe")]);

        Assert.True(Gone(listed));
        Assert.False(left.HasExited);
        Cleanup.Stop([play.Exe]); // nothing of it runs now
    }

    [Fact]
    public void FoldersAreLookedForInDownloadsTheDesktopAndAboveEachRunningOldProgram()
    {
        var above = Path.Combine(tmp.Path, "unpacked");
        var roots = Cleanup.Roots([Path.Combine(above, "play-win-x64", "play.exe")]);

        Assert.Contains(above, roots);
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), roots);
        Assert.True(roots.Length >= 3); // and Downloads, where Windows tells its place
    }

    GameInstall GameWithStrayLog(out string log)
    {
        var root = Path.Combine(tmp.Path, "install");
        var exe = Path.Combine(root, "game", "client.exe").Also(Files.Touch);
        log = Path.Combine(root, "run.netlog").Also(Files.Touch);
        return new(root, exe);
    }

    [Fact]
    public async Task TheFirstStartFindsTheOldSetupOnceAndCleaningStopsItsProgramsAndDeletesItsFoldersAndLogs()
    {
        var play = Probe("play", "unpacked", "play-win-x64");
        Files.Touch(Path.Combine(tmp.Path, "unpacked", "play-win-x64", "settings.json"));
        var proc = Start(play);
        var game = GameWithStrayLog(out var log);
        var service = new LauncherCleanup(() => game, Self, true, () => true);

        var found = await service.FindAsync();

        Assert.NotNull(found);
        Assert.Contains(play.Exe, found.Programs);
        Assert.Contains(Path.Combine(tmp.Path, "unpacked", "play-win-x64"), found.Folders);
        Assert.Equal([log], found.Logs);
        Assert.True(found.KitKept);
        Assert.Null(await service.FindAsync()); // asked once

        var mine = new OldSetup([play.Exe], [Path.Combine(tmp.Path, "unpacked", "play-win-x64")], [log], true);
        Assert.Equal(Result.Success, await service.CleanAsync(mine));
        Assert.True(Gone(proc));
        Assert.False(Directory.Exists(Path.Combine(tmp.Path, "unpacked", "play-win-x64")));
        Assert.False(File.Exists(log));
        Assert.True(File.Exists(game.ClientExe)); // the game itself is never touched
    }

    [Fact]
    public async Task NothingIsFoundOnALaterStartAndAKitThatCannotBeReadDoesNotStopTheLookup()
    {
        Assert.Null(await new LauncherCleanup(() => null, Self, false, () => true).FindAsync()); // not the first start
        Assert.Null(await new LauncherCleanup(() => null, null, true, () => true).FindAsync()); // no exe of its own

        var game = GameWithStrayLog(out var log);
        foreach (Exception unreadable in new Exception[] { new InvalidOperationException("no server_url"), new IOException("hosts locked"), new UnauthorizedAccessException() })
        {
            var found = await new LauncherCleanup(() => game, Self, true, () => throw unreadable).FindAsync();
            Assert.Equal([log], found!.Logs);
            Assert.Null(found.KitKept);
        }
    }

    [Fact]
    public async Task ACleanThatCannotDeleteAFolderSaysWhyAndLeavesItsOtherPaths()
    {
        var locked = Path.Combine(tmp.Path, "locked", "play-win-x64");
        var file = Path.Combine(locked, "play.exe").Also(Files.Touch);
        var fine = Path.Combine(tmp.Path, "fine", "play-win-x64").Also(d => Files.Touch(Path.Combine(d, "play.exe")));
        using var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = await new LauncherCleanup(() => null, Self, true).CleanAsync(new OldSetup([], [locked, fine], [], null));

        Assert.False(result.Ok);
        Assert.False(string.IsNullOrEmpty(result.Error));
        Assert.True(Directory.Exists(locked));
        Assert.False(Directory.Exists(fine));
    }
}
