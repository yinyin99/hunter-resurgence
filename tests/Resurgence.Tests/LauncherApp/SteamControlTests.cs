using System.Diagnostics;
using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>What the launcher asks of Steam (close it, start it, write its launch option) against a stand-in Steam folder; the real Steam and its registry keys are never touched.
/// One at a time: the start of Steam is remembered in one place for the whole process.</summary>
[Collection("ProcessState")]
public sealed class SteamControlTests : IDisposable
{
    const string Id = "4242";
    static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(10);

    readonly TempDir tmp = new("steamctl-");

    public void Dispose()
    {
        Steam.StopStarted(null); // forgets the process a test started
        tmp.Dispose();
    }

    /// <summary>A Steam folder whose steam.exe is a console program that ends at once whatever it is given.</summary>
    string SteamFolder()
    {
        var dir = Path.Combine(tmp.Path, "Steam");
        Directory.CreateDirectory(dir);
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), Path.Combine(dir, "steam.exe"));
        return dir;
    }

    [Fact]
    public void ShutdownAsksOnceAndWaitsForSteamToGoUntilItsTimeIsUp()
    {
        var dir = SteamFolder();
        Assert.True(Steam.Shutdown(TimeSpan.Zero, () => false, null, Poll)); // not running: nothing to do, whatever the folder
        var checks = new Queue<bool>([true, true, false]); // running when asked, still running at the first look, gone at the second
        Assert.True(Steam.Shutdown(TimeSpan.FromSeconds(10), () => checks.Dequeue(), dir, Poll));
        Assert.Empty(checks);
        Assert.False(Steam.Shutdown(TimeSpan.FromMilliseconds(100), () => true, dir, Poll)); // it stays: the wait ran out
    }

    [Fact]
    public void ShutdownOfASteamThatCannotBeAskedIsFalse()
    {
        Assert.False(Steam.Shutdown(TimeSpan.Zero, () => true, null, Poll)); // no Steam folder
        Assert.False(Steam.Shutdown(TimeSpan.Zero, () => true, tmp.Path, Poll)); // no steam.exe in it
        var broken = Path.Combine(tmp.Path, "Broken");
        Files.Write(Path.Combine(broken, "steam.exe"), "not a program");
        Assert.False(Steam.Shutdown(TimeSpan.Zero, () => true, broken, Poll)); // Windows cannot start it
    }

    [Fact]
    public void StartingSteamQuietlyNeedsItsExeAndIsTrueOnceItStarted()
    {
        Assert.False(Steam.StartSilent(null, () => false));
        Assert.False(Steam.StartSilent(tmp.Path, () => false));
        var broken = Path.Combine(tmp.Path, "Broken");
        Files.Write(Path.Combine(broken, "steam.exe"), "not a program");
        Assert.False(Steam.StartSilent(broken, () => false));

    }

    /// <summary>The start of Steam as a stand-in that stays alive: records what it was asked, so what the launcher may stop later shows.</summary>
    sealed class Started : IDisposable
    {
        public readonly ProbeProcess Probe = new("steam");
        public readonly List<string> Asked = [];
        public readonly List<Process> Processes = [];
        public Process? Start(ProcessStartInfo info)
        {
            Asked.Add(info.Arguments);
            var p = Probe.Start();
            Processes.Add(p);
            return p;
        }
        public void Dispose() { foreach (var p in Processes) p.Dispose(); Probe.Dispose(); }
    }

    [Fact]
    public void ASteamTheLauncherStartedIsAskedToExitLaterAndOneThatRanBeforeNeverIs()
    {
        using var steam = new Started();
        var dir = Path.GetDirectoryName(steam.Probe.Exe)!;

        Assert.True(Steam.StartSilent(dir, () => false, steam.Start)); // none ran: this one is the launcher's to stop
        Steam.StopStarted(dir, steam.Start);
        Assert.Equal(["-silent", "-shutdown"], steam.Asked);
        Steam.StopStarted(dir, steam.Start); // asked once: it is forgotten
        Assert.Equal(2, steam.Asked.Count);

        steam.Asked.Clear();
        Assert.True(Steam.StartSilent(dir, () => true, steam.Start)); // one ran already: not the launcher's to stop
        Steam.StopStarted(dir, steam.Start);
        Assert.Equal(["-silent"], steam.Asked);
    }

    [Fact]
    public void AStartedSteamThatHasGoneByItselfIsNotAskedToExit()
    {
        using var steam = new Started();
        var dir = Path.GetDirectoryName(steam.Probe.Exe)!;
        Assert.True(Steam.StartSilent(dir, () => false, steam.Start));
        steam.Processes[0].Kill(true);
        steam.Processes[0].WaitForExit(5000); // restarted by an update, or handed over: nobody can prove which process is ours now

        Steam.StopStarted(dir, steam.Start);

        Assert.Equal(["-silent"], steam.Asked);
    }

    // ---------- the dialog's service ----------

    // Steam's own layout: tabs, CRLF, an app's block with its launch option
    static string Vdf(string? option) => string.Join("\r\n",
        "\"UserLocalConfigStore\"", "{", "\t\"Software\"", "\t{", "\t\t\"Valve\"", "\t\t{", "\t\t\t\"Steam\"", "\t\t\t{", "\t\t\t\t\"apps\"", "\t\t\t\t{",
        $"\t\t\t\t\t\"{Id}\"", "\t\t\t\t\t{", "\t\t\t\t\t\t\"Playtime\"\t\t\"5\"",
        option is null ? "" : $"\t\t\t\t\t\t\"LaunchOptions\"\t\t\"{option.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"",
        "\t\t\t\t\t}", "\t\t\t\t}", "\t\t\t}", "\t\t}", "\t}", "}", "").Replace("\r\n\r\n", "\r\n");

    sealed class Pc
    {
        public bool Running;
        public bool ClosesWhenAsked = true;
        public bool StartWorks = true;
        public int Closed, Started;
        public string? Vdf;
        public SteamOnPc Real => new(() => Vdf, () => Running, _ => { Closed++; if (ClosesWhenAsked) Running = false; return ClosesWhenAsked; }, () => { Started++; Running = true; return StartWorks; });
    }

    (LauncherSteamOption Service, LauncherEnv Env, Pc Pc, string Exe, string Vdf) Service(string? option, bool installed = true, bool running = false)
    {
        var vdf = Path.Combine(tmp.Path, "localconfig.vdf");
        File.WriteAllText(vdf, Vdf(option));
        var exe = Path.Combine(tmp.Path, "Launcher", "HunterResurgence.exe");
        var env = new LauncherEnv(Path.Combine(tmp.Path, "launcher.json"), new LauncherLog(Path.Combine(tmp.Path, "launcher.log"))) { Settings = new Settings(Id, "client.exe") };
        var pc = new Pc { Vdf = vdf, Running = running };
        return (new LauncherSteamOption(env, () => installed ? exe : null, pc.Real), env, pc, exe, vdf);
    }

    [Fact]
    public async Task TheDialogReadsTheLineTheOptionNowAndWhetherSteamRuns()
    {
        var (service, _, pc, exe, _) = Service("-mine");
        var info = await service.ReadAsync();
        Assert.Equal((SteamOption.Line(exe), true, true, "-mine", false, false), (info.Line, info.Installed, info.CanSet, info.Current, info.Ours, info.Running));

        pc.Running = true;
        Assert.True((await service.ReadAsync()).Running);

        var (ours, _, _, ourExe, _) = Service(SteamOption.Line(Path.Combine(tmp.Path, "Launcher", "HunterResurgence.exe")));
        Assert.True((await ours.ReadAsync()).Ours);
        Assert.Equal(SteamOption.Line(ourExe), (await ours.ReadAsync()).Line);

        // not installed by the Setup (a dev run, an unpacked launcher): the line is for copying only, nothing can be set
        var (copy, _, _, _, _) = Service(null, installed: false);
        var unpacked = await copy.ReadAsync();
        Assert.Equal((SteamOption.Line(Environment.ProcessPath!), false, false), (unpacked.Line, unpacked.Installed, unpacked.CanSet));
    }

    [Fact]
    public async Task ASettingsFileThatCannotBeParsedLeavesTheDialogWithNothingToSet()
    {
        var (service, _, pc, _, vdf) = Service(null);
        File.WriteAllBytes(vdf, [195, 40]); // not UTF-8: refused, never replaced
        var info = await service.ReadAsync();
        Assert.False(info.CanSet);
        Assert.Equal(Texts.S("Steam.Unreadable"), (await service.SetAsync()).Result.Error);
        Assert.Equal(new byte[] { 195, 40 }, File.ReadAllBytes(vdf));

        pc.Vdf = null; // no signed-in user's file at all
        Assert.False((await service.ReadAsync()).CanSet);
    }

    [Fact]
    public async Task SettingTheOptionWritesItKeepsWhatWasThereAndLeavesASteamThatStayedOpenAlone()
    {
        var (service, env, pc, exe, vdf) = Service("-mine");

        var (result, restarted) = await service.SetAsync();

        Assert.True(result.Ok);
        Assert.False(restarted);
        Assert.Equal(SteamOption.Line(exe), SteamOption.Current(vdf, Id));
        Assert.Equal("-mine", Prefs.Load(env.PrefsPath).SteamOptionBefore); // what Uninstall puts back
        Assert.Equal((0, 0), (pc.Closed, pc.Started));

        var again = await service.SetAsync(); // already ours: nothing to write, Steam stays as it is
        Assert.True(again.Result.Ok);
        Assert.False(again.Restarted);
    }

    [Fact]
    public async Task ARunningSteamIsClosedForTheWriteAndStartedAgainAndOneThatWillNotCloseKeepsTheOption()
    {
        var (service, _, pc, exe, vdf) = Service(null, running: true);
        var (result, restarted) = await service.SetAsync();
        Assert.True(result.Ok);
        Assert.True(restarted);
        Assert.Equal((1, 1), (pc.Closed, pc.Started));
        Assert.Equal(SteamOption.Line(exe), SteamOption.Current(vdf, Id));

        var (stuck, _, stays, _, stuckVdf) = Service("-mine", running: true);
        stays.ClosesWhenAsked = false;
        var refused = await stuck.SetAsync();
        Assert.Equal(Texts.S("Steam.NoClose"), refused.Result.Error);
        Assert.False(refused.Restarted);
        Assert.Equal("-mine", SteamOption.Current(stuckVdf, Id));

        var (late, _, quiet, _, _) = Service(null, running: true);
        quiet.StartWorks = false; // Steam does not start again: the Start button does
        Assert.False((await late.SetAsync()).Restarted);
    }

    [Fact]
    public async Task TheDialogIsDueOnceADayUnlessTheOptionIsOursNothingCanBeSetOrThePlayerSaidNeverAgain()
    {
        var (service, env, _, _, _) = Service(null);
        Assert.True(await service.DueAsync());
        Assert.False(await service.DueAsync()); // offered a moment ago
        env.Prefs.SteamOptionAsked = DateTimeOffset.UtcNow.AddDays(-2);
        Assert.True(await service.DueAsync());

        service.NotAgain();
        env.Prefs.SteamOptionAsked = null;
        Assert.False(await service.DueAsync());
        Assert.True(Prefs.Load(env.PrefsPath).SteamOptionNever);

        var (ours, _, _, exe, _) = Service(SteamOption.Line(Path.Combine(tmp.Path, "Launcher", "HunterResurgence.exe")));
        Assert.False(await ours.DueAsync());
        var (copy, _, _, _, _) = Service(null, installed: false);
        Assert.False(await copy.DueAsync());
    }
}
