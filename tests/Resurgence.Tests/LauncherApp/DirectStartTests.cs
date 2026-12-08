using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Launcher;
using Resurgence.Services;
using Resurgence.Services.Mocks;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The direct connection (docs/launcher.md#direct-connection): the decision at each start, the fallback to the player kit, the remote switch and the failure mark.</summary>
public class DirectStartTests
{
    const string Canonical = "game.example.test", Host = "play.example.test";
    static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    static readonly MockLauncherBridge Rest = new(NullLogger<MockLauncherBridge>.Instance);

    /// <summary>A PC with the known exe, the server's name announced and the player kit set up; what each start did is in <see cref="Starts"/>.</summary>
    sealed class Pc : IDisposable
    {
        readonly TempDir dir = new("direct-");
        public readonly Prefs Prefs = new() { DirectHost = Host };
        public DateTimeOffset Now = T0;
        public bool Kit = true;
        public bool HostsBlock = true;
        public string? Sha = LogLock.Known.ExeSha256;
        public string Version = "1.0.0";
        public bool Steam;
        /// <summary>The fresh read of the server's switch at each start; null: none.</summary>
        public Func<Task<bool>>? Read;
        /// <summary>The pre-flight of the announced name; null: none.</summary>
        public Func<string, Task<Preflight>>? Probe;
        public TimeSpan? PreflightWithin;
        public ILogger? Log;
        /// <summary>"kit" or "direct:&lt;name&gt;" for each start.</summary>
        public readonly List<string> Starts = [];
        /// <summary>The game's arguments of each start.</summary>
        public readonly List<string> Args = [];
        /// <summary>A direct start; by default a session that connected (its netlog's connect answered 200) and exited 0.</summary>
        public Func<GameStart> Direct;
        /// <summary>Runs in each kit start, as the patches would.</summary>
        public Action? KitHook;
        public TimeSpan? LodgeClearWithin;
        public readonly string Exe;
        public readonly RunHistory History;

        public Pc()
        {
            Exe = Path.Combine(dir.Path, "client.exe");
            // the archive set, so that the install check passes
            for (var i = 0; i < 12; i++)
                foreach (var ext in new[] { ".arc", ".tab" }) Files.Touch(Path.Combine(dir.Path, "game", "archives", $"pc{i}{ext}"));
            File.WriteAllText(Exe, "");
            History = new(Path.Combine(dir.Path, "runs.json"));
            Direct = () => Session(200);
        }

        int netlogs;

        /// <summary>A direct game that wrote its netlog (<see cref="Netlog"/>, then <paramref name="tail"/>) beside the exe and exited with <paramref name="code"/>.</summary>
        public GameStart Session(int? status, int code = 0, string tail = "")
        {
            var path = Path.Combine(dir.Path, $"{++netlogs}_20261101_1200.netlog");
            File.WriteAllText(path, Netlog(status) + tail);
            // written after the start, whatever this PC's clock says
            File.SetLastWriteTimeUtc(path, new DateTime(2100, 1, 1, 0, 0, netlogs, DateTimeKind.Utc));
            return new(Exited(code));
        }

        public string Folder => dir.Path;
        public DirectMode Mode() => new(Prefs, () => { }, Version, Canonical, () => Kit, _ => Sha, () => Now, () => HostsBlock, read: Read, probe: Probe, preflightWithin: PreflightWithin, log: Log);

        /// <summary>Another copy of the game runs (started by the player, Steam or the launcher's next start), started after the last game ended.</summary>
        public bool Running;
        /// <summary>
        /// As on Windows: a game the launcher started stays listed by name after its exit while the launcher holds its handle (until the watch disposes it), with its <see cref="Helpers"/>. Off by default: most tests start twice
        /// without a watch between.
        /// </summary>
        public bool Zombies;
        /// <summary>With <see cref="Zombies"/>: the helper processes of the game's embedded browser (the same exe name), started with the game, still listed a moment after it ended.</summary>
        public int Helpers;
        readonly List<int> listed = [];

        /// <summary>Before any game ended, and after: the start times of the processes listed.</summary>
        static readonly DateTime Before = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), After = new(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>The client processes listed by name: the games this launcher started and their helpers while their handles are open (<see cref="Zombies"/>), and another copy (<see cref="Running"/>).</summary>
        IReadOnlyList<ClientProcess> Listed() => [.. listed.Select(id => new ClientProcess(id, 0, Before)), .. Running ? [new ClientProcess(1, 0, After)] : Array.Empty<ClientProcess>()];

        GameProcess Listing(GameProcess game)
        {
            if (!Zombies) return game;
            var id = 1000 * (Starts.Count + 1);
            int[] ids = [id, .. Enumerable.Range(id + 1, Helpers)];
            listed.AddRange(ids);
            return new(game.WindowVisible, game.ExitCode, () => listed.RemoveAll(ids.Contains)) { Id = id, Image = game.Image, Read = game.Read };
        }

        /// <summary>How often the PC's WinHTTP setup was asked for (#1150); it answers with a fixed text.</summary>
        public int WinHttpCalls;
        public const string WinHttp = "proxy 64-bit none, 32-bit none; DefaultSecureProtocols 64-bit not set, 32-bit 2048";
        /// <summary>The memory of every game a kit start makes: readable, with a failed connect in it, so that a read of a kit start would show (#1150: never read).</summary>
        public readonly GameConnectTests.Fake KitMemory = new(0, 12029);

        public LauncherBridge Bridge(ProblemReporter? reports = null, TimeSpan? earlyWithin = null, InstallChecks? checks = null, TimeSpan? retryWithin = null, ILogger? log = null, Func<string?, TimeSpan, Task<bool>>? stopClient = null, TimeSpan? noWindowWithin = null, TimeSpan? routerWithin = null) => new(() => new(dir.Path, Exe), Rest, _ => Listed().Count > 0,
            i => { Starts.Add("kit"); Args.Add(i.Arguments); KitHook?.Invoke(); return Listing(KitMemory.Game()); }, LauncherFakes.Signed, null, poll: TimeSpan.FromMilliseconds(1), history: History, reports: reports, startWithSteam: () => Steam,
            direct: Mode(), earlyWithin: earlyWithin, checks: checks, processes: _ => Listed(), retryWithin: retryWithin, lodgeClearWithin: LodgeClearWithin, log: log, connectEvery: TimeSpan.FromMilliseconds(1), winHttp: () => { WinHttpCalls++; return WinHttp; }, stopClient: stopClient, noWindowWithin: noWindowWithin, routerWithin: routerWithin,
            startDirect: (i, host) => { Starts.Add("direct:" + host); Args.Add(i.Arguments); var s = Direct(); return s.Game is { } game ? s with { Game = Listing(game) } : s; });

        /// <summary>A problem reporter that sends by itself (consent auto) into this PC's folder.</summary>
        public ProblemReporter Reports()
        {
            Prefs.ReportConsent = "auto";
            var diagnostics = new Diagnostics(() => new(dir.Path, Exe), [], "1.0.0", History.Load, ReportsFolder, () => [], () => [], () => [], _ => [], dumps: _ => [], popups: _ => []);
            return new(diagnostics, Prefs, () => { });
        }

        public string ReportsFolder => Path.Combine(dir.Path, "reports");

        /// <summary>The report.json of the first report built, waiting for it: the bridge builds it off the start's thread, and the zip is listed while it is still being written (it cannot be opened then).</summary>
        public async Task<string> SentReport()
        {
            for (var i = 0; ; i++)
            {
                try
                {
                    if ((Directory.Exists(ReportsFolder) ? Directory.GetFiles(ReportsFolder, "*.zip").FirstOrDefault() : null) is { } zip)
                    {
                        using var z = ZipFile.OpenRead(zip);
                        using var json = new StreamReader(z.GetEntry("report.json")!.Open());
                        return json.ReadToEnd();
                    }
                }
                catch (IOException) when (i < 1000) { } // still being written
                if (i >= 1000) throw new TimeoutException("no report was built");
                await Task.Delay(10);
            }
        }

        public void Dispose() => dir.Dispose();
    }

    /// <summary>A game that has exited with <paramref name="code"/> after showing a window.</summary>
    static GameProcess Exited(int code) => new(() => true, () => code);

    /// <summary>
    /// A netlog as the game writes it (times in UTC, the first line says so): its connect request, answered with <paramref name="status"/> (0: no reply, an empty body, then the game's local error page), null: no answer.
    /// </summary>
    static string Netlog(int? status) =>
        "12:00:00.100\tLog initialized at local time: TZ(Romance Standard Time) 13:00:00.100 + Bias(-60)min = UTC\n" +
        "12:00:01.200\tCGameStateInit::OnEnter()\n" +
        $"12:00:01.201\tV1 -> POST https://{Host}/v1/json/client/connect\n" +
        "12:00:01.201\tV1 -> body: {\"client_version\":1}\n" +
        (status is { } s ? $"12:00:01.450\tV1 <- {s}: https://{Host}/v1/json/client/connect | body: {(s == 200 ? "{\"account\": {\"account_id\": 1}}" : "")}\n" : "") +
        (status == 200 ? "12:00:01.460\tApplyLoadCompletion - success: true\n" : "12:00:01.460\tApplyLoadCompletion - success: false\n12:00:01.461\tLoadBrowserSite: webgui/error_loading.html\n");

    /// <summary>A hunt, then the player's own quit: a clean quit (<see cref="GameLog.QuitCleanly"/>).</summary>
    const string Hunted = "12:00:05.000\tCGameStateRun::OnEnter()\n12:00:10.000\tCGame::m_ExitGameEvent\n";

    [Fact]
    public async Task ADirectStartWithoutTheHostsBlockTurnsTheCrashReporterOff()
    {
        using var pc = new Pc { HostsBlock = false };
        var log = new GooseCallTests.Lines();
        var b = pc.Bridge(log: log);
        bool? retargeted = true; // the patch's own result: the call written and read back
        pc.Direct = () => new(new GameConnectTests.Fake(200).Game(), CrashRedirected: retargeted);
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.StartsWith(LauncherBridge.NoCrashReports + " " + LauncherBridge.BrowserSwitches + " /connect:srv://x ", pc.Args[^1]);
        await b.WhenGameExitsAsync();
        Assert.Equal((true, true), (pc.History.Load()[^1].CrashReporterOff, pc.History.Load()[^1].CrashRedirected));
        Assert.Contains(log.Seen, l => l.StartsWith("Game process started", StringComparison.Ordinal) && l.EndsWith("crash reporter redirected", StringComparison.Ordinal));
        retargeted = false; // the redirect refused: the reporter stays off
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal((true, false), (pc.History.Load()[^1].CrashReporterOff, pc.History.Load()[^1].CrashRedirected));
        Assert.EndsWith("crash reporter off", log.Seen.Last(l => l.StartsWith("Game process started", StringComparison.Ordinal)));

        // with the block in place its reports reach the server through the forwarder: kept
        pc.HostsBlock = true;
        retargeted = null;
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.StartsWith(LauncherBridge.BrowserSwitches + " /connect:srv://x ", pc.Args[^1]);
        await b.WhenGameExitsAsync();
        Assert.Equal((false, (bool?)null), (pc.History.Load()[^1].CrashReporterOff, pc.History.Load()[^1].CrashRedirected));

        // a kit start never changes it, block or not
        pc.HostsBlock = false;
        (pc.Prefs.OldConnection, pc.Prefs.OldConnectionVersion) = (true, pc.Version);
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "direct:" + Host, "direct:" + Host, "kit"], pc.Starts);
        Assert.DoesNotContain(LauncherBridge.NoCrashReports, pc.Args[^1]);
    }

    [Fact]
    public async Task ADirectStartPointsTheGameAtTheAnnouncedNameAndRecordsIt()
    {
        using var pc = new Pc();
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host], pc.Starts);
        var exit = await b.WhenGameExitsAsync();
        Assert.Null(exit!.Direct);
        var run = Assert.Single(pc.History.Load());
        Assert.Equal(("direct", "applied"), (run.Connection, run.HostPatch));
    }

    [Fact]
    public async Task ARefusedDirectStartWithTheKitSetUpStartsWithTheKitAtOnceRemembersItAndSendsAReport()
    {
        using var pc = new Pc { Direct = () => new(null, "place 3 holds other values") };
        var b = pc.Bridge(pc.Reports());
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
        await b.WhenGameExitsAsync();
        Assert.Equal(("kit", "refused: place 3 holds other values"), (pc.History.Load()[^1].Connection, pc.History.Load()[^1].HostPatch));
        // the operator sees the fallback
        Assert.Contains("\"trigger\": \"patch\"", await pc.SentReport());
        // the next start uses the kit without trying
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "kit", "kit"], pc.Starts);
    }

    [Fact]
    public async Task ARefusedDirectStartWithoutTheKitFailsAndSendsAReport()
    {
        using var pc = new Pc { Kit = false, Direct = () => new(null, "the game's built-in host name is not game_web_host") };
        var b = pc.Bridge(pc.Reports());
        Assert.Equal("Launch.Unsupported", b.StartGame("srv://x").Error);
        Assert.Equal(["direct:" + Host], pc.Starts);
        Assert.Null(pc.Prefs.DirectFailed); // without the kit there is nothing else to use
        var run = Assert.Single(pc.History.Load());
        Assert.Equal(("direct", "refused: the game's built-in host name is not game_web_host", false), (run.Connection, run.HostPatch, run.WindowSeen));
        Assert.Contains("\"trigger\": \"patch\"", await pc.SentReport());
    }

    [Fact]
    public void ARefusedDirectRetryWithoutSteamFallsBackLikeTheFirstTry()
    {
        // the Steam start quits with 16010; its retry without Steam is refused by the host patch
        var tries = new Queue<GameStart>([new(Exited(16010)), new(null, "place 3 holds other values")]);
        using var pc = new Pc { Steam = true, Direct = tries.Dequeue };
        Assert.True(pc.Bridge().StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "direct:" + Host, "kit"], pc.Starts);
        Assert.DoesNotContain("/steam", pc.Args[^1]);
        Assert.Equal(T0, pc.Prefs.DirectFailed);

        tries = new([new(Exited(16010)), new(null, "place 3 holds other values")]);
        using var bare = new Pc { Steam = true, Kit = false, Direct = tries.Dequeue };
        Assert.Equal("Launch.Unsupported", bare.Bridge().StartGame("srv://x").Error);
        Assert.Equal(["direct:" + Host, "direct:" + Host], bare.Starts);
    }

    [Fact]
    public void TheSwitchOffThePrefOrAnUnknownExeUseTheKit()
    {
        using var off = new Pc();
        off.Prefs.DirectHost = null;
        using var pref = new Pc();
        (pref.Prefs.OldConnection, pref.Prefs.OldConnectionVersion) = (true, pref.Version);
        using var unknown = new Pc { Sha = new string('0', 64) };
        using var unreadable = new Pc { Sha = null };
        foreach (var pc in new[] { off, pref, unknown, unreadable })
        {
            Assert.True(pc.Bridge().StartGame("srv://x").Ok);
            Assert.Equal(["kit"], pc.Starts);
        }
        // a launcher without the direct connection starts as before
        using var none = new Pc();
        var plain = new LauncherBridge(() => new(none.Folder, none.Exe), Rest, _ => false, _ => { none.Starts.Add("kit"); return Exited(0); }, LauncherFakes.Signed, null, startWithSteam: () => false);
        Assert.True(plain.StartGame("srv://x").Ok);
        Assert.Equal(["kit"], none.Starts);
    }

    [Fact]
    public async Task NoNetlogAndTheCouldNotConnectCodeMarkTheFailureAndStartAgainWithTheKit()
    {
        using var pc = new Pc { Direct = () => new(Exited(DirectMode.CouldNotConnect)) };
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.Equal(T0, pc.Prefs.DirectFailed);
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        Assert.Null(exit!.Direct); // the kit game's exit is the one told
        Assert.Equal(("false", "exit code 16002"), (pc.History.Load()[0].Connected, pc.History.Load()[0].ConnectEvidence));
        // the next start uses the kit at once
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "kit", "kit"], pc.Starts);
        // a kit start's exit marks nothing
        Assert.Null((await b.WhenGameExitsAsync())!.Direct);
    }

    // #1311: the join reports what the process of THIS start has; a start that is not patched (another exe) and a replacement process never inherit the last answer
    [Fact]
    public void AStartThatIsNotPatchedNeverInheritsTheLastStartsLodgePatches()
    {
        using var pc = new Pc();
        pc.Direct = () => { GameProcess.LodgePatches = true; return pc.Session(200); };  // the patched exe: Patch left the answer true
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.True(b.JoinsLodges);
        pc.Direct = () => pc.Session(200);  // another exe: nothing calls Patch
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.False(b.JoinsLodges);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKitRetryOfTheSameStartClearsTheJoinsLodgeFlagBeforeItStartsAndSetsItOnlyWhenPatched(bool kitPatched)
    {
        using var pc = new Pc { Direct = () => { GameProcess.LodgePatches = true; return new(Exited(DirectMode.CouldNotConnect)); } };
        var b = pc.Bridge();
        var told = new List<(string, bool)>();
        var startsWhenCleared = new List<int>();
        b.LodgePatchesChanged += async (url, ok) => { await Task.Delay(30); told.Add((url, ok)); startsWhenCleared.Add(pc.Starts.Count); };  // the start of the replacement waits for it
        pc.KitHook = () => GameProcess.LodgePatches = kitPatched;
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.True(b.JoinsLodges);  // the direct process applied all of them
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        // cleared while only the direct process had started (so a lost later report fails safe to false), then true only for a patched replacement
        Assert.Equal(kitPatched ? [("srv://x", false), ("srv://x", true)] : [("srv://x", false)], told);
        Assert.Equal(1, startsWhenCleared[0]);
        Assert.Equal(kitPatched, b.JoinsLodges);
    }

    // the clear can take seconds: a copy of the game or a newer start made meanwhile must still stop the kit retry (the guard is the last look before the start)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGameStartedWhileTheLodgeFlagIsClearedHoldsTheKitRetry(bool newerStart)
    {
        using var pc = new Pc();
        var fails = true;
        pc.Direct = () => { var first = fails; fails = false; return first ? new(Exited(DirectMode.CouldNotConnect)) : pc.Session(200); };
        var b = pc.Bridge();
        b.LodgePatchesChanged += async (_, _) =>
        {
            await Task.Delay(30);
            if (newerStart) Assert.True(b.StartGame("srv://x").Ok); else pc.Running = true;
        };
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(newerStart ? 2 : 1, pc.Starts.Count);  // the direct start (and the player's own newer one), no kit retry on top
    }

    [Fact]
    public async Task AClearThatTheServerDoesNotTakeInTimeDoesNotStopTheKitRetry()
    {
        using var pc = new Pc { Direct = () => { GameProcess.LodgePatches = true; return new(Exited(DirectMode.CouldNotConnect)); }, LodgeClearWithin = TimeSpan.FromMilliseconds(50) };
        var log = new GooseCallTests.Lines();
        var b = pc.Bridge(log: log);
        var asked = 0;
        b.LodgePatchesChanged += (_, _) => { asked++; return new TaskCompletionSource().Task; };  // never answered
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);  // started anyway
        Assert.Equal(1, asked);
        Assert.Contains(log.Seen, l => l.Contains("did not take the lodge flag"));
    }

    [Fact]
    public async Task ADirectGameThatNeverOpensAWindowIsEndedNotMarkedAndNotStartedAgainWithTheKit()
    {
        var ended = false;
        using var pc = new Pc { Direct = () => new(new GameProcess(() => false, () => ended ? 1 : null)) };
        var b = pc.Bridge(stopClient: (_, _) => { ended = true; return Task.FromResult(false); }, noWindowWithin: TimeSpan.FromMilliseconds(30));
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = (await b.WhenGameExitsAsync().WaitAsync(TimeSpan.FromSeconds(10)))!;
        Assert.Equal(("nowindow", null), (exit.Cause, exit.Direct));
        Assert.Equal(["direct:" + Host], pc.Starts); // no second start
        Assert.Null(pc.Prefs.DirectFailed); // the game never got as far as the connection: nothing is learned of it
    }

    // #1217 with #1215: a game the watch ended for showing no window exits 1 too, in the netlog's network start-up: it is told as nowindow, never as a router close
    [Fact]
    public async Task AGameTheWatchEndedForNoWindowIsNeverARouterClose()
    {
        var ended = false;
        using var pc = new Pc();
        pc.Direct = () => { pc.Session(200, 1, Searching); return new(new GameProcess(() => false, () => ended ? 1 : null)); };
        var b = pc.Bridge(stopClient: (_, _) => { ended = true; return Task.FromResult(false); }, noWindowWithin: TimeSpan.FromMilliseconds(30));
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = (await b.WhenGameExitsAsync().WaitAsync(TimeSpan.FromSeconds(10)))!;
        Assert.Equal((1, "nowindow", false), (exit.ExitCode, exit.Cause, exit.Router));
    }

    [Fact]
    public async Task AFallbackGameWithoutSteamThatQuitsWithoutAWindowIsNotMarkedNorStartedAgainWithTheKit()
    {
        // the start with Steam quits with 16010, the direct fallback without Steam quits by itself with the could-not-connect code and never showed a window
        var tries = 0;
        using var pc = new Pc { Steam = true, Direct = () => new(++tries == 1 ? Exited(16010) : new GameProcess(() => false, () => DirectMode.CouldNotConnect)) };
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = (await b.WhenGameExitsAsync().WaitAsync(TimeSpan.FromSeconds(10)))!;
        Assert.Equal(["direct:" + Host, "direct:" + Host], pc.Starts); // no start with the kit
        Assert.Null(pc.Prefs.DirectFailed);
        Assert.Null(exit.Direct); // the dialog does not say that the next starts use the old setup
        Assert.Equal("connect", exit.Cause);
    }

    [Fact]
    public async Task WithoutTheKitAFailedDirectStartStaysDirectAndTellsWhetherTheServerAnswers()
    {
        var answers = true;
        using var pc = new Pc { Kit = false, Direct = () => new(Exited(DirectMode.CouldNotConnect)), Read = () => Task.FromResult(answers) };
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal("setup", (await b.WhenGameExitsAsync())!.Direct); // the server answers the launcher: the old setup is offered
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "direct:" + Host], pc.Starts);
        answers = false;
        Assert.Equal("offline", (await b.WhenGameExitsAsync())!.Direct);
    }

    [Fact]
    public void EachStartReadsTheSwitchOnceAndTheServerTurnsItOffAtOnce()
    {
        var reads = 0;
        string? announced = Host;
        using var pc = new Pc();
        var mode = pc.Mode();
        pc.Read = () => { reads++; mode.Announce(announced); return Task.FromResult(true); };
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(1, reads);
        announced = null; // the operator turns it off: the very next start uses the kit
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(2, reads);
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);

        // a server that does not answer: the saved name is used
        using var down = new Pc { Read = () => throw new HttpRequestException("no route") };
        Assert.True(down.Bridge().StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host], down.Starts);
    }

    [Fact]
    public void TheStartsDecisionAlsoDecidesItsSetupCheck()
    {
        using var pc = new Pc();
        // the dashboard's view says kit (and the kit is not ready); the start, decided direct, is not held by it
        var checks = new InstallChecks(() => new(pc.Folder, pc.Exe), "1", () => Task.FromResult<long?>(null), () => true, () => "Kit.NoHosts", _ => false, blocks: () => [], direct: _ => false);
        Assert.True(pc.Bridge(checks: checks).StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host], pc.Starts);
    }

    [Fact]
    public void TheFirstFailureHoldsFor24HoursAndALauncherUpdateOrADirectSessionThatLastedClearsIt()
    {
        using var pc = new Pc();
        var mode = pc.Mode();
        Assert.False(mode.Ended(DirectMode.CouldNotConnect, TimeSpan.FromSeconds(40)).Connected); // a slow connect failure (the game's connect and receive time-outs are 30 and 60 s) marks it too
        Assert.Equal("the last direct start could not connect", mode.KitReason(pc.Exe));
        pc.Now = T0 + TimeSpan.FromHours(23);
        Assert.NotNull(mode.KitReason(pc.Exe));
        pc.Now = T0 + TimeSpan.FromHours(24);
        Assert.Null(mode.KitReason(pc.Exe));

        pc.Now = T0;
        mode.Fail();
        pc.Version = "1.0.1";
        Assert.Null(pc.Mode().KitReason(pc.Exe));
        Assert.Null(pc.Prefs.DirectFailed);

        mode = pc.Mode();
        mode.Fail();
        Assert.Null(mode.Ended(0, TimeSpan.FromMinutes(4)).Connected);
        Assert.NotNull(mode.KitReason(pc.Exe));
        Assert.Null(mode.Ended(0, TimeSpan.FromMinutes(6)).Connected);
        Assert.Null(mode.KitReason(pc.Exe));
        // the could-not-connect code after a session that lasted is no failure of the connection: it clears the mark
        mode.Fail();
        Assert.Null(mode.Ended(DirectMode.CouldNotConnect, TimeSpan.FromMinutes(6)).Connected);
        Assert.Null(mode.KitReason(pc.Exe));
    }

    [Fact]
    public void ASecondFailureWithNoDirectSessionBetweenHoldsSevenDays()
    {
        using var pc = new Pc();
        var mode = pc.Mode();
        mode.Fail();
        pc.Now = T0 + TimeSpan.FromHours(25);
        Assert.Null(mode.KitReason(pc.Exe)); // the first hold is over: one more direct try
        Assert.False(mode.Ended(DirectMode.CouldNotConnect, TimeSpan.FromSeconds(3)).Connected);
        pc.Now = T0 + TimeSpan.FromHours(25) + TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1);
        Assert.NotNull(mode.KitReason(pc.Exe));
        pc.Now = T0 + TimeSpan.FromHours(25) + TimeSpan.FromDays(7);
        Assert.Null(mode.KitReason(pc.Exe));
        // a session that lasted resets the count: the next failure holds 24 hours again
        Assert.Null(mode.Ended(0, TimeSpan.FromMinutes(6)).Connected);
        mode.Fail();
        pc.Now += TimeSpan.FromHours(24);
        Assert.Null(mode.KitReason(pc.Exe));
    }

    [Fact]
    public void AnotherAnnouncedNameClearsTheMark()
    {
        using var pc = new Pc();
        var mode = pc.Mode();
        mode.Fail();
        mode.Fail();
        mode.Announce("play2.example.test");
        Assert.Null(mode.KitReason(pc.Exe));
        Assert.Equal((null, 0), (pc.Prefs.DirectFailed, pc.Prefs.DirectFailures));
        // the switch turned off and on with the same name keeps it
        mode.Fail();
        mode.Announce(null);
        mode.Announce("play2.example.test");
        Assert.NotNull(mode.KitReason(pc.Exe));
    }

    [Fact]
    public async Task ASlowCouldNotConnectExitWithoutTheKitMarksTheFailureAndTheDialogSaysSo()
    {
        using var pc = new Pc { Kit = false, Direct = () => new(Exited(DirectMode.CouldNotConnect)) };
        var b = pc.Bridge(earlyWithin: TimeSpan.Zero); // the exit comes after the early window
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.False(exit!.Early);
        Assert.Equal("setup", exit.Direct);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
    }

    [Fact]
    public void TheNetlogTellsWhetherTheConnectRequestWasAnswered()
    {
        Assert.Equal((true, (int?)200), GameLog.Connect(Netlog(200)));
        Assert.Equal((true, (int?)0), GameLog.Connect(Netlog(0))); // the incident: no reply, an empty body
        Assert.Equal((true, (int?)null), GameLog.Connect(Netlog(null)));
        Assert.Equal((false, (int?)null), GameLog.Connect("12:00:00.100\tLog initialized at local time: TZ() 12:00:00.100 + Bias(0)min = UTC\n12:00:01.200\tCGameStateInit::OnEnter()\n"));
        // another call's answer is not the connect's
        Assert.Equal((true, (int?)null), GameLog.Connect(Netlog(null) + $"12:00:02.000\tV1 <- 200: https://{Host}/v1/json/client/other | body: {{}}\n"));
        // the evidence, in its order
        Assert.Equal(new(false, "netlog status 0"), DirectMode.Verdict((true, 0), 0, TimeSpan.FromSeconds(3)));
        Assert.Equal(new(false, "netlog status 0"), DirectMode.Verdict((true, 0), 0, TimeSpan.FromMinutes(10)));
        Assert.Equal(new(false, "netlog connect without answer"), DirectMode.Verdict((true, null), 0, TimeSpan.FromMinutes(4)));
        Assert.Equal(new(null, "netlog connect without answer, over 5 minutes"), DirectMode.Verdict((true, null), 0, TimeSpan.FromMinutes(10)));
        Assert.Equal(new(true, "netlog status 200"), DirectMode.Verdict((true, 200), DirectMode.CouldNotConnect, TimeSpan.FromSeconds(3)));
        Assert.Equal(new(false, "exit code 16002"), DirectMode.Verdict((false, null), DirectMode.CouldNotConnect, TimeSpan.FromSeconds(40)));
        Assert.Equal(new(null, "exit code 3236495362, the game did not start"), DirectMode.Verdict((true, 0), LauncherBridge.Blocked, TimeSpan.FromSeconds(3)));
        // no evidence that the game tried: unknown, however short the session
        Assert.Equal(new(null, "none"), DirectMode.Verdict(null, 0, TimeSpan.FromSeconds(3)));
        Assert.Equal(new(null, "none"), DirectMode.Verdict((false, null), 1, TimeSpan.FromSeconds(3)));
        Assert.Equal(new(null, "none"), DirectMode.Verdict(null, 1, TimeSpan.FromSeconds(90)));
    }

    /// <summary>An invented connect address, in the shape the game logs it.</summary>
    const string ConnectUrl = "https://" + Host + "/v1/json/client/connect";

    [Fact]
    public void TheIncidentsAndAHealthySessionsLineShapesAreRead()
    {
        // the incident's shape: tab-separated, no reply a moment after the request, "| body: " with nothing after it, then the game's local error page
        var incident = $"08:15:02.100\tV1 -> POST {ConnectUrl}\n08:15:02.100\tV1 -> body: {{\"client_version\":1,\"g_data\":{{\"_is64bit\":true}}}}\n" +
            $"08:15:02.220\tV1 <- 0: {ConnectUrl} | body: \n08:15:02.260\tLoadBrowserSite: webgui/error_loading.html\n";
        Assert.Equal((true, (int?)0), GameLog.Connect(incident));
        Assert.Equal((true, (int?)0), GameLog.Connect(incident.Replace("\n", "\r\n"))); // Windows line ends
        Assert.Equal((true, (int?)0), GameLog.Connect(incident.Replace("| body: \n", "| body:\n"))); // the line trimmed
        // a healthy session's shape: its answer's body cut where the line ends
        var healthy = $"09:40:10.300\tV1 -> POST {ConnectUrl}\n09:40:11.050\tV1 <- 200: {ConnectUrl} | body: {{\"account\": {{\"account_id\": 1\n";
        Assert.Equal((true, (int?)200), GameLog.Connect(healthy));
    }

    [Fact]
    public void ARequestLineCutShortIsNoRequestWithoutAnAnswer()
    {
        // the game's debug line can be cut short and logged again whole in the same millisecond
        const string Cut = "08:15:02.100\tV1 -> POST https://" + Host + "/v1/json/cli\n";
        Assert.Equal((true, (int?)200), GameLog.Connect(Cut + $"08:15:02.100\tV1 -> POST {ConnectUrl}\n08:15:02.220\tV1 <- 200: {ConnectUrl} | body: {{}}\n"));
        Assert.Equal((true, (int?)200), GameLog.Connect($"08:15:02.100\tV1 -> POST {ConnectUrl}\n08:15:02.220\tV1 <- 200: {ConnectUrl} | body: {{}}\n" + Cut));
        Assert.Equal((false, (int?)null), GameLog.Connect(Cut)); // alone it is no connect request: the other evidence decides
    }

    [Fact]
    public void OnlyANetlogWrittenSinceTheStartCountsInUtc()
    {
        using var dir = new TempDir("netlog-");
        // the start, in this PC's local time (UTC+1): 12:00:00 UTC
        var start = new DateTimeOffset(2026, 3, 4, 13, 0, 0, TimeSpan.FromHours(1));
        var older = Path.Combine(dir.Path, "100_20260304_1159.netlog");
        File.WriteAllText(older, Netlog(200));
        File.SetLastWriteTimeUtc(older, new DateTime(2026, 3, 4, 11, 59, 0, DateTimeKind.Utc));
        Assert.Null(GameLog.Connect(dir.Path, start)); // an older session's 200 never counts
        var mine = Path.Combine(dir.Path, "200_20260304_1200.netlog");
        File.WriteAllText(mine, Netlog(0));
        File.SetLastWriteTimeUtc(mine, new DateTime(2026, 3, 4, 12, 0, 4, DateTimeKind.Utc));
        Assert.Equal((true, (int?)0), GameLog.Connect(dir.Path, start));
        Assert.Null(GameLog.Connect(dir.Path, start.AddSeconds(5)));
        Assert.Null(GameLog.Connect(Path.Combine(dir.Path, "gone"), start));
    }

    [Fact]
    public async Task TheIncidentReplayIsMarkedAndStartsAgainWithTheKitExactlyOnce()
    {
        // the game's connect request answered with status 0, its local error page, exit 0 within seconds; the kit is set up
        using var pc = new Pc();
        pc.Direct = () => pc.Session(0);
        var b = pc.Bridge(pc.Reports());
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.Equal(T0, pc.Prefs.DirectFailed);
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        Assert.Equal(pc.Args[0], pc.Args[1]); // the same server and number
        Assert.Equal("Launch.DirectRetry", b.StartNote);
        var runs = pc.History.Load();
        Assert.Equal(("direct", "false", "netlog status 0"), (runs[0].Connection, runs[0].Connected, runs[0].ConnectEvidence));
        Assert.Equal(("kit", null), (runs[1].Connection, runs[1].Connected)); // the kit start is not judged: never a third start
        Assert.Null(exit!.Direct);
        Assert.Contains("\"trigger\": \"short\"", await pc.SentReport());
        // the next start has no note of its own yet
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Null(b.StartNote);
        Assert.Equal(3, pc.Starts.Count);
    }

    [Fact]
    public async Task TheIncidentReplayWithoutTheKitOpensTheCouldNotConnectDialog()
    {
        using var pc = new Pc { Kit = false, Read = () => Task.FromResult(true) };
        pc.Direct = () => pc.Session(0);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.Equal(("setup", true), (exit!.Direct, exit.Early));
        Assert.Equal(["direct:" + Host], pc.Starts);
        Assert.Null(b.StartNote);
    }

    // #1118: the connect answer that only comes at the game's 60 s receive time-out (a network that freezes the CDN connection after its first 16 KB). The shape of a real start with an invented host and body:
    // the request, the game's WAITING line every 15 s, the status line at the time-out, the game quits
    const string CutWaits =
        $"12:00:16.200\tV1 WAITING: {ConnectUrl} | 15000 ms elapsed...\n12:00:31.200\tV1 WAITING: {ConnectUrl} | 30000 ms elapsed...\n" +
        $"12:00:46.200\tV1 WAITING: {ConnectUrl} | 45000 ms elapsed...\n12:01:01.200\tV1 WAITING: {ConnectUrl} | 60000 ms elapsed...\n";

    static string CutNetlog(int status = 200) =>
        "12:00:00.100\tLog initialized at local time: TZ(Romance Standard Time) 13:00:00.100 + Bias(-60)min = UTC\n12:00:01.200\tCGameStateInit::OnEnter()\n" +
        $"12:00:01.201\tV1 -> POST {ConnectUrl}\n12:00:01.201\tV1 -> body: {{\"client_version\":1}}\n" + CutWaits +
        $"12:01:01.250\tV1 <- {status}: {ConnectUrl} | body: {{\"account\": {{\"acc\n12:01:01.300\tApplyLoadCompletion - success: false\n";

    /// <summary>A slow connect that did arrive, at 20 s, and led to a hunt: its heartbeats follow.</summary>
    const string SlowButComplete =
        $"12:00:01.201\tV1 -> POST {ConnectUrl}\n12:00:16.200\tV1 WAITING: {ConnectUrl} | 15000 ms elapsed...\n12:00:21.250\tV1 <- 200: {ConnectUrl} | body: {{\"account\": {{\"acc\n" +
        "12:00:25.000\tCGameStateRun::OnEnter()\n12:00:30.000\tV1 -> POST https://" + Host + "/v1/json/client/heartbeat\n12:00:30.200\tV1 <- 200: https://" + Host + "/v1/json/client/heartbeat | body: {}\n";

    [Fact]
    public void AConnectThatWaitedTheWholeReceiveTimeOutWithoutAHeartbeatIsACutReply()
    {
        Assert.True(GameLog.ReplyCut(CutNetlog()));
        Assert.True(GameLog.ReplyCut(CutNetlog(0))); // the game's own 0 at the time-out
        Assert.True(GameLog.ReplyCut(CutNetlog().Replace("\n", "\r\n"))); // Windows line ends
        Assert.Equal((true, (int?)200), GameLog.Connect(CutNetlog())); // the old reading: connected
        // not cut: a slow connect that arrived (a WAITING line of 15 s only) and led to a hunt, a connect that waited 60 s and still led to one, the heartbeat's own wait, a quick connect
        Assert.False(GameLog.ReplyCut(SlowButComplete));
        Assert.False(GameLog.ReplyCut(CutNetlog() + $"12:01:05.000\tV1 -> POST https://{Host}/v1/json/client/heartbeat\n"));
        // the 60000 line is the request's whole wait: a reply that trickled in after 61 s was read all the same, whatever came next (a tutorial's own calls, a game closed in its start-up, a failed join)
        var read = "12:01:01.260\tread_from_json: clients=1 local_index=0 host_index=0 host_user_id=1 user_id=1 is_host=1 singleplayer=1\n";
        Assert.False(GameLog.ReplyCut(CutNetlog() + $"12:01:09.000\tV1 -> POST https://{Host}/v1/json/client/heartbeatScenario\n12:01:12.000\tV1 -> POST https://{Host}/v1/json/client/ping\n"));
        Assert.False(GameLog.ReplyCut(CutNetlog() + read + "12:01:08.000\tCGameStateInit::OnExit()\n12:01:09.000\tCGameStateNetworkStartup::OnEnter()\n12:01:12.000\tWM_CLOSE\n"));
        Assert.False(GameLog.ReplyCut(CutNetlog() + "12:01:08.000\tCGameStateInit::OnExit()\n"));
        Assert.False(GameLog.ReplyCut(CutNetlog() + read));
        // the server's own answers anywhere in the connect's tries are no cut: 503s, then the final 0 at the time-out
        Assert.False(GameLog.ReplyCut(CutNetlog(0).Replace("12:00:01.201\tV1 -> body", $"12:00:01.250\tV1 <- 503: {ConnectUrl} | body: \n12:00:01.201\tV1 -> body")));
        Assert.False(GameLog.ReplyCut(SlowButComplete.Replace("15000 ms", "60000 ms").Replace("/connect |", "/heartbeat |")));
        Assert.False(GameLog.ReplyCut(Netlog(200)));
        Assert.False(GameLog.ReplyCut(""));
    }

    [Fact]
    public void ACutReplyIsNotConnectedWithItsOwnReasonWhateverTheAnswerWas()
    {
        var ran = TimeSpan.FromSeconds(62);
        foreach (int? status in new int?[] { 200, 0 })
        {
            var verdict = DirectMode.Verdict((true, status), 0, ran, replyCut: true);
            Assert.Equal((false, true), (verdict.Connected, verdict.Cut));
            Assert.StartsWith("reply cut", verdict.Evidence);
        }
        // a start that never got going (0, or no answer line) and whose game memory read names a connect-phase error keeps its failure mark and kit retry; a read that timed out, 200 or missing is the cut
        Assert.Equal(new DirectVerdict(false, "netlog status 0"), DirectMode.Verdict((true, 0), 0, ran, new ConnectResult(0, 12029), replyCut: true)); // the game's own 0 at the connect's failure: not a cut
        Assert.Equal(new DirectVerdict(false, "game memory status 0, Windows error 12029 (cannot connect)"), DirectMode.Verdict((true, null), 0, ran, new ConnectResult(0, 12029), replyCut: true));
        Assert.Equal(new DirectVerdict(false, "game memory status 0, Windows error 12007 (name not resolved)"), DirectMode.Verdict((true, null), 0, ran, new ConnectResult(0, 12007), replyCut: true));
        Assert.True(DirectMode.Verdict((true, 0), 0, ran, new ConnectResult(0, 12002), replyCut: true).Cut);
        Assert.True(DirectMode.Verdict((true, 0), 0, ran, new ConnectResult(200, 0), replyCut: true).Cut);
        Assert.True(DirectMode.Verdict((true, 200), 0, ran, new ConnectResult(0, 12029), replyCut: true).Cut); // the netlog's 200 wins over the read, as before
        // the evidence keeps the answer
        Assert.Equal("reply cut (netlog status 200): the connect waited the game's 60 s receive time-out and nothing followed it", DirectMode.Verdict((true, 200), 0, ran, replyCut: true).Evidence);
        Assert.StartsWith("reply cut (netlog status 0)", DirectMode.Verdict((true, 0), 0, ran, replyCut: true).Evidence);
        // no answer line (a 90 s wait, the game then closed or the server dead) is no cut: the old verdict, failure mark and kit retry
        Assert.Equal(new DirectVerdict(false, "netlog connect without answer"), DirectMode.Verdict((true, null), 0, TimeSpan.FromSeconds(90), replyCut: true));
        // the same answers without the cut keep their old verdicts; the server's own answers and a game that never started are no cut
        Assert.Equal(new DirectVerdict(true, "netlog status 200"), DirectMode.Verdict((true, 200), 0, ran));
        Assert.Equal(new DirectVerdict(null, "netlog status 503, the server's own answer"), DirectMode.Verdict((true, 503), 0, ran, replyCut: true));
        Assert.Equal(new DirectVerdict(null, "exit code 3236495362, the game did not start"), DirectMode.Verdict((true, 200), LauncherBridge.Blocked, ran, replyCut: true));
    }

    [Fact]
    public async Task ACutReplyOpensTheDialogWithTheAdviceAndIsRecordedAndSentWithTheNextHunt()
    {
        using var pc = new Pc { Kit = false, Read = () => Task.FromResult(true) };
        pc.Direct = () => pc.Session(200, 0, CutWaits);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.Equal("cut", exit!.Direct); // not "setup": the old setup relays to the same host
        var run = pc.History.Load()[0];
        Assert.Equal("false", run.Connected);
        Assert.StartsWith("reply cut", run.ConnectEvidence);
        Assert.Equal(("direct", "the server announces it, the last start's reply was cut"), await b.NextConnectionAsync()); // POST /auth/launch sends it with the next hunt
        // a start that connects ends it
        pc.Direct = () => pc.Session(200, 0, Hunted);
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(("direct", "the server announces it"), await b.NextConnectionAsync());
    }

    [Fact]
    public async Task ACutReplyWithTheKitSetUpIsNotStartedAgainWithTheKitAndTheDialogGivesTheAdvice()
    {
        using var pc = new Pc();
        pc.Direct = () => pc.Session(200, 0, CutWaits);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host], pc.Starts); // no second start with the kit
        Assert.Null(b.StartNote);
        Assert.Equal("cut", exit!.Direct);
        Assert.Null(pc.Prefs.DirectFailed); // no mark: the next start is direct again, not a kit start that would hide the advice
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "direct:" + Host], pc.Starts);
    }

    [Fact]
    public async Task ASlowButCompleteConnectStaysConnected()
    {
        using var pc = new Pc { Kit = false, Read = () => Task.FromResult(true) };
        pc.Direct = () => pc.Session(200, 0, SlowButComplete + Hunted);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Null((await b.WhenGameExitsAsync())!.Direct);
        var run = pc.History.Load()[0];
        Assert.Equal(("true", "netlog status 200"), (run.Connected, run.ConnectEvidence));
    }

    // #1217: the game looks for the router in CGameStateNetworkStartup (up to ~30 s, the window not responding) and the player closes it there
    const string Searching = "12:00:02.000\tCGameStateInit::OnExit()\n12:00:02.000\tCGameStateNetworkStartup::OnEnter()\n12:00:02.010\tFindFirstFreePort port: 32303\n";
    const string Searched = Searching + "12:00:08.000\tUPNP_GetValidIGD\n12:00:08.010\tCGameStateNetworkStartup::OnExit()\n12:00:08.010\tCGameStateLoad::OnEnter() - substate 0\n";

    [Fact]
    public void ARunIsInNetworkStartupWhenItEnteredTheStateAndNeverLeftIt()
    {
        Assert.True(GameLog.InNetworkStartup(Netlog(200) + Searching)); // closed during the search: the search's own lines are not written yet
        Assert.True(GameLog.InNetworkStartup(Netlog(200) + Searching + "12:00:08.000\tUPNP_GetValidIGD\n12:00:08.100\tWM_CLOSE\n")); // closed while it waits for the punch-through server
        Assert.False(GameLog.InNetworkStartup(Netlog(200) + Searched));
        Assert.False(GameLog.InNetworkStartup(Netlog(200) + Searched + Hunted));
        Assert.False(GameLog.InNetworkStartup(Netlog(200))); // closed before the state
    }

    [Theory]
    [InlineData(Searching, 0, true, true)] // closed
    [InlineData(Searching, -805306369, true, true)] // Windows ended the game that did not respond (AppHang)
    [InlineData(Searching, 0, false, true)] // closed after the early window
    [InlineData(Searched, 0, true, false)] // left the state: the router search is not what it waited for
    [InlineData(Searching, 1, true, true)] // Task Manager's End task
    [InlineData(Searching, 16002, true, false)] // the game's own code names its cause
    [InlineData(Searching, -1073741819, true, false)] // a real crash (an access violation) keeps its crash advice
    [InlineData(Searching, -1073740791, false, false)] // a real crash after the early window
    public async Task AGameClosedInNetworkStartupNamesTheRouterSearch(string tail, int code, bool early, bool router)
    {
        using var pc = new Pc();
        pc.Direct = () => pc.Session(200, code, tail);
        var b = pc.Bridge(earlyWithin: early ? null : TimeSpan.Zero);
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = (await b.WhenGameExitsAsync())!;
        Assert.Equal((early, router), (exit.Early, exit.Router));
    }

    [Fact]
    public async Task ARunOfAMinuteOrMoreIsNotARouterClose()
    {
        using var pc = new Pc();
        pc.Direct = () => pc.Session(200, 0, Searching);
        var b = pc.Bridge(earlyWithin: TimeSpan.Zero, routerWithin: TimeSpan.Zero); // any run lasts as long as the limit
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.False((await b.WhenGameExitsAsync())!.Router);
    }

    [Fact]
    public async Task AConnectedSessionIsNotMarked()
    {
        using var pc = new Pc { Probe = _ => Task.FromResult(new Preflight(true, "HTTP 404")) };
        pc.Direct = () => pc.Session(200, 0, Hunted);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Null((await b.WhenGameExitsAsync())!.Direct);
        Assert.Null(pc.Prefs.DirectFailed);
        Assert.Equal(["direct:" + Host], pc.Starts);
        var run = Assert.Single(pc.History.Load());
        Assert.Equal(("true", "netlog status 200", true, "reachable: HTTP 404"), (run.Connected, run.ConnectEvidence, run.QuitCleanly, run.Preflight));
        Assert.Null(run.Trigger);
    }

    // #1150: the game's connect result read from its memory (no netlog here): status 0 with the Windows error is logged at once, recorded with the PC's WinHTTP setup, and decides; the kit starts once, as with the netlog
    [Fact]
    public async Task TheGamesConnectErrorIsLoggedRecordedAndTheKitStartsOnce()
    {
        using var pc = new Pc();
        pc.Direct = () => new(new GameConnectTests.Fake(0, 12175).Game());
        var log = new GooseCallTests.Lines();
        var b = pc.Bridge(log: log);
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
        var runs = pc.History.Load();
        Assert.Equal(("false", "game memory status 0, Windows error 12175 (secure failure)"), (runs[0].Connected, runs[0].ConnectEvidence));
        Assert.Equal((0, "12175 secure failure", Pc.WinHttp), (runs[0].ConnectStatus, runs[0].ConnectError, runs[0].WinHttp));
        Assert.Equal(((int?)null, (string?)null, (string?)null), (runs[1].ConnectStatus, runs[1].ConnectError, runs[1].WinHttp));
        Assert.Equal(0, pc.KitMemory.Reads); // the kit's game is never read
        Assert.Equal(1, pc.WinHttpCalls);
        Assert.Contains("\"connect_error\": \"12175 secure failure\"", File.ReadAllText(Path.Combine(pc.Folder, "runs.json")));
        Assert.Contains("The game's connect: status 0, Windows error 12175 (secure failure)", log.Seen);
        Assert.Contains("The PC's WinHTTP setup: " + Pc.WinHttp, log.Seen);
    }

    [Fact]
    public async Task AGameThatReadsStatus200IsConnectedWithoutError()
    {
        using var pc = new Pc();
        pc.Direct = () => new(new GameConnectTests.Fake(200).Game());
        var log = new GooseCallTests.Lines();
        var b = pc.Bridge(log: log);
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Null((await b.WhenGameExitsAsync())!.Direct);
        Assert.Equal(["direct:" + Host], pc.Starts);
        Assert.Null(pc.Prefs.DirectFailed);
        var run = Assert.Single(pc.History.Load());
        Assert.Equal(("true", "game memory status 200", 200, (string?)null, (string?)null), (run.Connected, run.ConnectEvidence, run.ConnectStatus, run.ConnectError, run.WinHttp));
        Assert.Equal(0, pc.WinHttpCalls);
        Assert.Contains("The game's connect: status 200", log.Seen);
    }

    // a chain that never becomes valid (a null pointer, memory that cannot be read, a reader that throws): nothing is recorded and the netlog decides as before, without an exception
    [Theory]
    [InlineData("null")]
    [InlineData("unreadable")]
    [InlineData("throws")]
    public async Task WithoutAReadTheNetlogDecides(string why)
    {
        using var pc = new Pc();
        var fake = new GameConnectTests.Fake(0, 12175);
        if (why == "null") fake.Values[GameConnectTests.Client + GameConnect.Known.Connection] = 0;
        if (why == "unreadable") fake.Values.Clear();
        if (why == "throws") fake.Throws = new InvalidOperationException("the process is gone");
        pc.Direct = () =>
        {
            pc.Session(0);
            return new(fake.Game());
        };
        var log = new GooseCallTests.Lines();
        var b = pc.Bridge(log: log);
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.True(fake.Reads > 0);
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        var run = pc.History.Load()[0];
        Assert.Equal(("false", "netlog status 0", (int?)null, (string?)null, Pc.WinHttp), (run.Connected, run.ConnectEvidence, run.ConnectStatus, run.ConnectError, run.WinHttp));
        Assert.Contains(log.Seen, l => l.StartsWith("The game's connect result was not read", StringComparison.Ordinal));
    }

    // the order of the evidence: the netlog's answer line first (200, the server's own answers, any other status), then a failed read (0 with an error), then the exit code 16002 within 5 minutes, then a read of 200, then a
    // request without answer and the rest; never against a game that did not start
    [Fact]
    public void TheNetlogsAnswerComesBeforeTheRead()
    {
        var twoHundred = new ConnectResult(200, 0);
        var failed = new ConnectResult(0, 12029);
        var five = TimeSpan.FromSeconds(5);
        Assert.Equal(new DirectVerdict(false, "netlog status 0"), DirectMode.Verdict((true, 0), 0, five, twoHundred));
        Assert.Equal(new DirectVerdict(true, "netlog status 200"), DirectMode.Verdict((true, 200), 0, five, failed));
        Assert.Equal(new DirectVerdict(null, "netlog status 401, the server's own answer"), DirectMode.Verdict((true, 401), 0, five, twoHundred));
        // only the request line: the read decides (the game's threads can lose the answer line)
        Assert.Equal(new DirectVerdict(true, "game memory status 200"), DirectMode.Verdict((true, null), 0, five, twoHundred));
        Assert.Equal(new DirectVerdict(false, "game memory status 0, Windows error 12029 (cannot connect)"), DirectMode.Verdict((true, null), 0, five, failed));
        Assert.Equal(new DirectVerdict(false, "game memory status 0, Windows error 12029 (cannot connect)"), DirectMode.Verdict(null, 0, TimeSpan.FromMinutes(30), failed));
        // the game's own could-not-connect exit, whatever the read says (something on the PC may answer the game in the server's place); a read of 200 decides without it
        Assert.Equal(new DirectVerdict(false, "exit code 16002 (game memory status 200)"), DirectMode.Verdict(null, DirectMode.CouldNotConnect, TimeSpan.FromSeconds(30), twoHundred));
        Assert.Equal(new DirectVerdict(true, "game memory status 200"), DirectMode.Verdict(null, 0, five, twoHundred));
        Assert.Equal(new DirectVerdict(true, "game memory status 200"), DirectMode.Verdict((true, null), 0, TimeSpan.FromMinutes(30), twoHundred)); // a long session whose answer line was lost
        // another read status leaves it to the rest
        Assert.Equal(new DirectVerdict(false, "netlog connect without answer"), DirectMode.Verdict((true, null), 0, TimeSpan.FromSeconds(40), new ConnectResult(403, 0)));
        Assert.Equal(new DirectVerdict(null, "none"), DirectMode.Verdict(null, 0, five, new ConnectResult(403, 0)));
        Assert.Equal(new DirectVerdict(null, "exit code 3221225781, the game did not start"), DirectMode.Verdict(null, LauncherBridge.DllNotFound, TimeSpan.FromSeconds(1), failed));
    }

    // a game whose connect something on the PC answered 200 in the server's place: the game exits 16002 after its 30 s, with the request and no answer in the netlog or no netlog; the read does not hide it
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReadOf200DoesNotHideTheCouldNotConnectExit(bool request)
    {
        using var pc = new Pc();
        pc.Direct = () =>
        {
            if (request) pc.Session(null);
            return new(new GameConnectTests.Fake(200).Game(code: DirectMode.CouldNotConnect));
        };
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
        var run = pc.History.Load()[0];
        Assert.Equal(("false", "exit code 16002 (game memory status 200)", 200), (run.Connected, run.ConnectEvidence, run.ConnectStatus));
    }

    // a short session whose answer line the game lost, its read 200, ended without 16002: connected, nothing marked or started again
    [Fact]
    public async Task ALostAnswerLineWithARead200IsConnected()
    {
        using var pc = new Pc();
        pc.Direct = () =>
        {
            pc.Session(null);
            return new(new GameConnectTests.Fake(200).Game());
        };
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host], pc.Starts);
        Assert.Null(pc.Prefs.DirectFailed);
        Assert.Equal(("true", "game memory status 200"), (pc.History.Load()[0].Connected, pc.History.Load()[0].ConnectEvidence));
    }

    // a start the watch never took is disposed by the next start: its read ends with it, though that game never says it exited
    [Fact]
    public async Task ADisposedStartsReadEnds()
    {
        using var pc = new Pc();
        var running = new GameConnectTests.Fake(16170, 0);
        var games = new Queue<GameProcess>([running.Game(() => false), new GameConnectTests.Fake(0, 12029).Game()]);
        pc.Direct = () => new(games.Dequeue());
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.True(b.StartGame("srv://x").Ok);
        await Task.Delay(200);
        var reads = running.Reads;
        Assert.True(reads > 0);
        await Task.Delay(200);
        Assert.Equal(reads, running.Reads);
        await b.WhenGameExitsAsync();
    }

    [Theory]
    [InlineData(LauncherBridge.Blocked, "blocked")]
    [InlineData(LauncherBridge.DllNotFound, "runtime")]
    [InlineData(LauncherBridge.EntryPointNotFound, "dll")]
    [InlineData(unchecked((int)3221226505u), "crash")]
    [InlineData(0, "closed")]
    public async Task AGameThatNeverReachedTheNetworkIsNoConnectionFailure(int code, string cause)
    {
        // no netlog of this start: the game never tried; its own cause dialog decides, nothing is marked or started again
        using var bare = new Pc { Kit = false, Read = () => Task.FromResult(true), Direct = () => new(Exited(code)) };
        var b = bare.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.Equal((null, cause), (exit!.Direct, exit.Cause));
        Assert.Null(bare.Prefs.DirectFailed);
        Assert.Equal("unknown", bare.History.Load()[^1].Connected);

        using var kit = new Pc { Direct = () => new(Exited(code)) };
        b = kit.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host], kit.Starts);
        Assert.Null(kit.Prefs.DirectFailed);
    }

    [Fact]
    public async Task AStartUpExitIsNoConnectionFailureEvenWithAConnectLine()
    {
        using var pc = new Pc();
        pc.Direct = () => pc.Session(0, LauncherBridge.Blocked);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host], pc.Starts);
        Assert.Null(pc.Prefs.DirectFailed);
    }

    [Fact]
    public void AConnectAnswerCountsWithoutItsRequestLine()
    {
        // the game's threads interleave: the request line may be lost or mangled, its answer is there
        Assert.Equal((true, (int?)200), GameLog.Connect($"09:40:11.050\tV1 <- 200: {ConnectUrl} | body: {{\"account\": {{\"account_id\": 1\n"));
        Assert.Equal((true, (int?)0), GameLog.Connect($"08:15:02.220\tV1 <- 0: {ConnectUrl} | body: \n"));
        Assert.Equal((true, (int?)200), GameLog.Connect($"09:40:11.050\tV1 <- 200: {ConnectUrl} | body: {{}}\n09:40:11.051\tV1 -> POST {ConnectUrl}\n")); // logged after its answer
    }

    [Fact]
    public void ALongSessionWhoseAnswerLineWasLostIsNotMarked()
    {
        using var pc = new Pc();
        var mode = pc.Mode();
        Assert.Null(mode.Ended(0, TimeSpan.FromMinutes(6), (true, null)).Connected);
        Assert.Null(pc.Prefs.DirectFailed);
        Assert.False(mode.Ended(0, TimeSpan.FromMinutes(4), (true, null)).Connected);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
    }

    [Fact]
    public async Task TheStartAgainKeepsSteam()
    {
        using var pc = new Pc { Steam = true };
        pc.Direct = () => pc.Session(0);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        Assert.Contains(" /steam", pc.Args[1]);
        Assert.Equal(pc.Args[0], pc.Args[1]);
        Assert.Equal("steam", pc.History.Load()[^1].Mode);
    }

    [Fact]
    public async Task TheExitedGameStillListedIsNoOtherCopy()
    {
        // the real path: one click (StartGame with Steam, then the UI's watch, ModalService.GameStarted's WhenGameExitsAsync); Windows still lists the exited game by name while the launcher holds its handle
        using var pc = new Pc { Steam = true, Zombies = true };
        pc.Direct = () => pc.Session(0);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Null((await b.WhenGameExitsAsync())!.Direct);
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        Assert.Equal("Launch.DirectRetry", b.StartNote);
    }

    [Fact]
    public async Task OnlyACopyStartedAfterTheGameEndedHoldsTheStartAgain()
    {
        // two helpers of the game's browser (the same exe name, started with it) outlive it by a moment: no other copy
        using var pc = new Pc { Zombies = true, Helpers = 2 };
        pc.Direct = () => pc.Session(0);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);

        // the same, and a copy started after the game ended: it is not started again
        using var other = new Pc { Zombies = true, Helpers = 2 };
        other.Direct = () => other.Session(0);
        b = other.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        other.Running = true;
        Assert.Equal("kit", (await b.WhenGameExitsAsync())!.Direct);
        Assert.Equal(["direct:" + Host], other.Starts);
    }

    [Fact]
    public async Task NoStartAgainWhenTheGameRunsAlready()
    {
        using var pc = new Pc();
        pc.Direct = () => pc.Session(0);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        pc.Running = true; // the player started it again himself
        Assert.Equal("kit", (await b.WhenGameExitsAsync())!.Direct);
        Assert.Equal(["direct:" + Host], pc.Starts);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
    }

    [Fact]
    public async Task NoStartAgainAfterANewerStart()
    {
        using var pc = new Pc();
        LauncherBridge b = null!;
        var first = true;
        // while the first game ends, the player starts the game again from the launcher
        pc.Direct = () =>
        {
            var session = pc.Session(0);
            if (!first) return session;
            first = false;
            return new(new GameProcess(() => true, () => { if (pc.Starts.Count == 1) Assert.True(b.StartGame("srv://x").Ok); return 0; }));
        };
        b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host, "direct:" + Host], pc.Starts);
    }

    [Fact]
    public async Task AManualStartMadeWhileTheRetryDecidesHoldsIt()
    {
        // the player clicks Start as soon as the failed game closes; his start's switch read takes its time while the watch decides
        var reading = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var reads = 0;
        using var pc = new Pc();
        pc.Read = async () =>
        {
            if (Interlocked.Increment(ref reads) == 2)
            {
                reading.SetResult();
                await release.Task;
            }
            return true;
        };
        pc.Direct = () =>
        {
            pc.Session(0);
            return new(new GameProcess(() => true, () => reading.Task.IsCompleted ? 0 : null)); // ends once the manual start is under way
        };
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var watch = b.WhenGameExitsAsync();
        var manual = Task.Run(() => b.StartGame("srv://x"), TestContext.Current.CancellationToken);
        await watch;
        release.SetResult();
        Assert.True((await manual).Ok);
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts); // one game: the player's
    }

    [Theory]
    [InlineData(401, null)] // the server's own answer: an expired, unknown or banned token
    [InlineData(500, null)] // the server is down or deploying
    [InlineData(503, null)]
    [InlineData(403, false)]
    [InlineData(0, false)] // no reply
    [InlineData(600, false)] // past the server errors
    [InlineData(1332820337, false)] // not an HTTP status: what a failed connect may log
    public async Task TheServersOwnAnswersAreNoConnectionFailure(int status, bool? connected)
    {
        Assert.Equal(connected, DirectMode.Verdict((true, status), 0, TimeSpan.FromSeconds(3)).Connected);
        using var pc = new Pc();
        pc.Direct = () => pc.Session(status);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(connected == false ? ["direct:" + Host, "kit"] : ["direct:" + Host], pc.Starts);
        Assert.Equal(connected == false ? T0 : null, pc.Prefs.DirectFailed);
    }

    [Fact]
    public async Task ARunOverFiveMinutesIsMarkedButNotStartedAgain()
    {
        // a game left on its error page for an hour, closed by the player: retryWithin zero stands for the 5 minutes run out
        using var pc = new Pc();
        pc.Direct = () => pc.Session(0);
        var b = pc.Bridge(retryWithin: TimeSpan.Zero);
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal("kit", (await b.WhenGameExitsAsync())!.Direct);
        Assert.Equal(["direct:" + Host], pc.Starts);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
    }

    [Fact]
    public async Task NoStartAgainWhenThePlayerClosedTheGame()
    {
        using var pc = new Pc();
        pc.Direct = () => pc.Session(0);
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.True((await b.CloseGameAsync()).Ok); // "Close the game"
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host], pc.Starts);
        Assert.Equal(T0, pc.Prefs.DirectFailed); // the session did not connect: marked all the same
    }

    [Fact]
    public async Task WithoutTheKitTheStartDoesNotWaitForThePreflight()
    {
        using var pc = new Pc { Kit = false, PreflightWithin = TimeSpan.FromSeconds(30) };
        pc.Probe = _ => new TaskCompletionSource<Preflight>().Task; // never answers
        var b = pc.Bridge();
        Assert.True((await Task.Run(() => b.StartGame("srv://x")).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)).Ok);
        Assert.Equal(["direct:" + Host], pc.Starts);
        await b.WhenGameExitsAsync();
        Assert.Null(pc.History.Load()[^1].Preflight); // not there in time: not recorded
    }

    [Fact]
    public void ADirectSessionOverFiveMinutesClearsTheMarkWhenItConnectedAndMarksItWhenItDidNot()
    {
        using var pc = new Pc();
        var mode = pc.Mode();
        mode.Fail();
        Assert.True(mode.Ended(0, TimeSpan.FromMinutes(6), (true, 200)).Connected);
        Assert.Null(pc.Prefs.DirectFailed);
        Assert.False(mode.Ended(0, TimeSpan.FromMinutes(6), (true, 0)).Connected);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
    }

    [Fact]
    public async Task AnUnreachableDirectHostUsesTheKitWhenItIsSetUpAndStaysDirectWithoutIt()
    {
        static Task<Preflight> Unreachable(string _) => throw new HttpRequestException(HttpRequestError.NameResolutionError, null, new System.Net.Sockets.SocketException(11001));
        const string Recorded = "unreachable: HttpRequestException(NameResolutionError)/SocketException 11001";
        using var kit = new Pc { Probe = Unreachable };
        var b = kit.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["kit"], kit.Starts);
        Assert.Null(kit.Prefs.DirectFailed); // no failure mark
        await b.WhenGameExitsAsync();
        Assert.Equal(("kit", Recorded), (kit.History.Load()[^1].Connection, kit.History.Load()[^1].Preflight));

        using var bare = new Pc { Kit = false, Probe = Unreachable };
        b = bare.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host], bare.Starts); // the game may get through where the launcher did not
        await b.WhenGameExitsAsync();
        Assert.Equal(("direct", Recorded), (bare.History.Load()[^1].Connection, bare.History.Load()[^1].Preflight));

        // a TLS failure names its Windows error, never a message
        Assert.Equal("HttpRequestException(SecureConnectionError)/AuthenticationException/Win32Exception 2148074277", DirectMode.Failure(new HttpRequestException(HttpRequestError.SecureConnectionError, "at a host",
            new System.Security.Authentication.AuthenticationException("at a host", new System.ComponentModel.Win32Exception(unchecked((int)2148074277u))))));
    }

    [Fact]
    public async Task ASlowPreflightRunsBesideTheSwitchReadAndHoldsTheStartNoLongerThanItsTimeOut()
    {
        var probed = new TaskCompletionSource();
        var beside = false;
        using var pc = new Pc { PreflightWithin = TimeSpan.FromMilliseconds(50) };
        pc.Probe = _ => { probed.TrySetResult(); return new TaskCompletionSource<Preflight>().Task; }; // never answers
        pc.Read = async () => { beside = await Task.WhenAny(probed.Task, Task.Delay(TimeSpan.FromSeconds(5))) == probed.Task; return true; };
        var b = pc.Bridge();
        Assert.True((await Task.Run(() => b.StartGame("srv://x")).WaitAsync(TimeSpan.FromSeconds(10))).Ok);
        Assert.True(beside);
        Assert.Equal(["kit"], pc.Starts); // no answer in time: unreachable
        await b.WhenGameExitsAsync();
        Assert.Equal("unreachable: TimeoutException", pc.History.Load()[^1].Preflight);
    }

    [Fact]
    public async Task ABlockedSetupCheckLeavesTheFailedDirectSessionToTheDialog()
    {
        using var pc = new Pc { Direct = () => new(Exited(DirectMode.CouldNotConnect)) };
        var mode = pc.Mode();
        // the kit is set up but another program holds port 443: the start again with the kit cannot be made
        var checks = new InstallChecks(() => new(pc.Folder, pc.Exe), "1", () => Task.FromResult<long?>(null), () => true, () => null, _ => false, blocks: () => [], portUser: p => p == 443 ? "webserver" : null,
            direct: g => mode.KitReason(g.ClientExe) is null);
        var b = new LauncherBridge(() => new(pc.Folder, pc.Exe), Rest, _ => false, _ => { pc.Starts.Add("kit"); return Exited(0); }, LauncherFakes.Signed, null, checks: checks, startWithSteam: () => false,
            poll: TimeSpan.FromMilliseconds(1), direct: mode, startDirect: (_, host) => { pc.Starts.Add("direct:" + host); return pc.Direct(); });
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal("kit", (await b.WhenGameExitsAsync())!.Direct);
        Assert.Equal(["direct:" + Host], pc.Starts);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
    }

    [Fact]
    public async Task AFirst12007WithABlockedSetupCheckSaysNothingAndASecondOneSaysTheNextStartUsesTheKit()
    {
        using var pc = new Pc { Probe = _ => Reached, Direct = () => new(new GameConnectTests.Fake(0, 12007).Game()) };
        var mode = pc.Mode();
        var checks = new InstallChecks(() => new(pc.Folder, pc.Exe), "1", () => Task.FromResult<long?>(null), () => true, () => null, _ => false, blocks: () => [], portUser: p => p == 443 ? "webserver" : null,
            direct: g => mode.KitReason(g.ClientExe) is null);
        var b = new LauncherBridge(() => new(pc.Folder, pc.Exe), Rest, _ => false, _ => { pc.Starts.Add("kit"); return Exited(0); }, LauncherFakes.Signed, null, checks: checks, startWithSteam: () => false,
            poll: TimeSpan.FromMilliseconds(1), connectEvery: TimeSpan.FromMilliseconds(1), direct: mode, startDirect: (_, host) => { pc.Starts.Add("direct:" + host); return pc.Direct(); });
        // the kit start cannot be made, but nothing is marked: no word of the old setup, the next start is direct
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Null((await b.WhenGameExitsAsync())!.Direct);
        Assert.Null(pc.Prefs.DirectFailed);
        Assert.Null(mode.KitReason(pc.Exe));
        // a second one within the day is marked: the next start does use it
        pc.Now = T0 + TimeSpan.FromHours(1);
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal("kit", (await b.WhenGameExitsAsync())!.Direct);
        Assert.Equal(["direct:" + Host, "direct:" + Host], pc.Starts);
    }

    [Fact]
    public void TheKitStartAfterARefusedPatchRunsTheSetupCheckAgain()
    {
        using var pc = new Pc { Direct = () => new(null, "place 3 holds other values") };
        var mode = pc.Mode();
        // the kit is set up but another program holds port 443: only a kit start is blocked by it
        var checks = new InstallChecks(() => new(pc.Folder, pc.Exe), "1", () => Task.FromResult<long?>(null), () => true, () => null, _ => false, blocks: () => [], portUser: p => p == 443 ? "webserver" : null,
            direct: g => mode.KitReason(g.ClientExe) is null);
        var b = new LauncherBridge(() => new(pc.Folder, pc.Exe), Rest, _ => false, _ => { pc.Starts.Add("kit"); return Exited(0); }, LauncherFakes.Signed, null, checks: checks, startWithSteam: () => false,
            direct: mode, startDirect: (_, host) => { pc.Starts.Add("direct:" + host); return pc.Direct(); });
        Assert.Equal("Check.Setup.Port", b.StartGame("srv://x").Error);
        Assert.Equal(["direct:" + Host], pc.Starts);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
    }

    [Theory]
    [InlineData("Play.example.test")]
    [InlineData("dev.example.test")]
    [InlineData("play.example.test/path")]
    public void AMalformedAnnouncedNameIsNotAnnounced(string name)
    {
        using var pc = new Pc();
        pc.Prefs.DirectHost = name;
        var mode = pc.Mode();
        Assert.Null(mode.Announced);
        Assert.Equal("the announced name is not a plain host name", mode.KitReason(pc.Exe));
        Assert.True(pc.Bridge().StartGame("srv://x").Ok);
        Assert.Equal(["kit"], pc.Starts);
        Assert.Equal(name, mode.Describe(pc.Exe).Host); // the report still names what the server sent
    }

    [Fact]
    public async Task TheBridgeTellsTheNextConnectionAndWhyAsTheProblemReportDoes()
    {
        using var pc = new Pc();
        var bridge = pc.Bridge();
        Assert.Equal(("direct", "the server announces it"), await bridge.NextConnectionAsync());
        (pc.Prefs.OldConnection, pc.Prefs.OldConnectionVersion) = (true, pc.Version);
        Assert.Equal(("kit", "the player chose the old connection setup"), await bridge.NextConnectionAsync());
    }

    [Fact]
    public async Task AFreshInstallTellsTheNextConnectionAfterReadingTheAnnouncement()
    {
        using var pc = new Pc();
        pc.Prefs.DirectHost = null;  // nothing saved yet: the first launch comes before the first read
        pc.Read = () => { pc.Prefs.DirectHost = Host; return Task.FromResult(true); };
        Assert.Equal(("direct", "the server announces it"), await pc.Bridge().NextConnectionAsync());
        // a server that does not announce it still says so
        pc.Prefs.DirectHost = null;
        pc.Read = () => Task.FromResult(true);
        Assert.Equal(("kit", "the server does not announce it"), await pc.Bridge().NextConnectionAsync());
    }

    [Fact]
    public async Task TheServerAnnouncesTheNameAnAnswerWithoutItTurnsItOffAndNoAnswerKeepsTheSavedOne()
    {
        using var pc = new Pc();
        var mode = pc.Mode();
        pc.Prefs.DirectHost = null;
        Assert.Equal<long?>(7, await InstallChecks.FetchBuild(Reply(HttpStatusCode.OK, "{\"build\": 7, \"direct_host\": \"" + Host + "\"}"), direct: mode));
        Assert.Equal(Host, mode.Announced);
        Assert.Null(mode.KitReason(pc.Exe));
        // the server does not answer, or answers nothing readable: the saved name is used
        foreach (var (code, body) in new[] { (HttpStatusCode.InternalServerError, "{}"), (HttpStatusCode.OK, "not json"), (HttpStatusCode.OK, "[1]") })
        {
            // the start's fresh read says the server did not answer (the exit dialog then says it cannot be reached)
            Assert.False(await InstallChecks.ReadSwitchAsync(Reply(code, body), null, mode));
            Assert.Equal(Host, pc.Prefs.DirectHost);
        }
        Assert.True(await InstallChecks.ReadSwitchAsync(Reply(HttpStatusCode.OK, "{\"build\": 7, \"direct_host\": \"" + Host + "\"}"), null, mode));
        // a reply without the field: off
        Assert.Equal<long?>(7, await InstallChecks.FetchBuild(Reply(HttpStatusCode.OK, "{\"build\": 7}"), direct: mode));
        Assert.Null(pc.Prefs.DirectHost);
        Assert.Equal("the server does not announce it", mode.KitReason(pc.Exe));
    }

    [Fact]
    public async Task TheServerTurnsTheDecompressionPatchOffWithFalseOnlyAndNoAnswerKeepsTheSavedSwitch()
    {
        using var pc = new Pc();
        var mode = pc.Mode();
        Assert.True(pc.Prefs.Compression);
        Assert.True(await InstallChecks.ReadSwitchAsync(Reply(HttpStatusCode.OK, "{\"build\": 7, \"direct_host\": \"" + Host + "\", \"compression\": false}"), null, mode));
        Assert.False(pc.Prefs.Compression);
        Assert.Equal(Host, mode.Announced);
        Assert.False(await InstallChecks.ReadSwitchAsync(Reply(HttpStatusCode.InternalServerError, "{}"), null, mode));
        Assert.False(pc.Prefs.Compression);
        foreach (var on in new[] { "{\"build\": 7}", "{\"build\": 7, \"compression\": true}", "{\"build\": 7, \"compression\": \"false\"}", "{\"build\": 7, \"compression\": 0}" })
        {
            Assert.True(await InstallChecks.ReadSwitchAsync(Reply(HttpStatusCode.OK, "{\"build\": 7, \"compression\": false}"), null, mode));
            Assert.True(await InstallChecks.ReadSwitchAsync(Reply(HttpStatusCode.OK, on), null, mode));
            Assert.True(pc.Prefs.Compression);
        }
    }

    [Fact]
    public async Task TheSetupCheckDoesNotBlockADirectStart()
    {
        using var pc = new Pc();
        InstallChecks Checks(bool direct) => new(() => new(pc.Folder, pc.Exe), "1", () => Task.FromResult<long?>(null), () => true, () => "Kit.NoHosts", _ => false, blocks: () => [], direct: _ => direct);
        var ok = (await Checks(true).RunAsync(false)).Single(c => c.Id == "setup");
        Assert.Equal(("ok", "direct"), (ok.Level, ok.Args!["connection"]));
        var blocked = (await Checks(false).RunAsync(false)).Single(c => c.Id == "setup");
        Assert.Equal(("block", "Kit.NoHosts", "setup"), (blocked.Level, blocked.Text, blocked.Fix));
        // and the start goes on directly
        var b = new LauncherBridge(() => new(pc.Folder, pc.Exe), Rest, _ => false, _ => { pc.Starts.Add("kit"); return Exited(0); }, LauncherFakes.Signed, null, checks: Checks(true), startWithSteam: () => false,
            direct: pc.Mode(), startDirect: (_, host) => { pc.Starts.Add("direct:" + host); return new(Exited(0)); });
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host], pc.Starts);
    }

    [Fact]
    public void TheReportSaysTheModeTheAnnouncedNameAndTheExeHash()
    {
        using var pc = new Pc();
        var mode = pc.Mode();
        var report = new Diagnostics(() => new(pc.Folder, pc.Exe), [], "1.0.0", () => [], Path.Combine(pc.Folder, "out"), () => [], () => [], () => [], _ => [], dumps: _ => [], popups: _ => [],
            connection: () => mode.Describe(pc.Exe)).Build("manual");
        using var z = ZipFile.OpenRead(report.Path);
        string Entry(string name) { using var r = new StreamReader(z.GetEntry(name)!.Open()); return r.ReadToEnd(); }
        Assert.Contains($"Connection of the next start: direct (the server announces it), announced host: {Host}", Entry("system.txt"));
        var json = Entry("report.json");
        Assert.Contains("\"connection\": \"direct\"", json);
        Assert.Contains($"\"direct_host\": \"{Host}\"", json);
        Assert.Contains($"\"exe_sha256\": \"{LogLock.Known.ExeSha256}\"", json);
    }

    [Fact]
    public void TheOldConnectionBoxIsLoggedKeptForItsVersionAndClearedOnceByAnother()
    {
        var log = new GooseCallTests.Lines();
        using var pc = new Pc { Log = log };
        var mode = pc.Mode();
        mode.Ended(0, TimeSpan.FromMinutes(6), (true, 200));
        pc.Prefs.OldConnection = true;
        mode.OldConnectionSaved(false, true);
        Assert.Contains(log.Seen, l => l.Contains("box was ticked") && l.Contains("true, netlog status 200"));
        Assert.Equal("1.0.0", pc.Prefs.OldConnectionVersion);
        // the same version keeps it, in this run and in the next
        Assert.Equal("the player chose the old connection setup", mode.KitReason(pc.Exe));
        Assert.Equal("the player chose the old connection setup", pc.Mode().KitReason(pc.Exe));
        mode.OldConnectionSaved(true, true); // saved again with the box left ticked: no new line
        Assert.Single(log.Seen, l => l.Contains("old connection setup box was"));

        // another version clears it, once, with its line
        pc.Version = "1.0.1";
        var next = pc.Mode();
        Assert.Null(next.KitReason(pc.Exe));
        Assert.Equal((false, null), (pc.Prefs.OldConnection, pc.Prefs.OldConnectionVersion));
        Assert.Contains(log.Seen, l => l.Contains("ticked under launcher 1.0.0: cleared for 1.0.1"));
        // the player ticks it again: it holds for that version; clearing it is logged too
        pc.Prefs.OldConnection = true;
        next.OldConnectionSaved(false, true);
        Assert.NotNull(next.KitReason(pc.Exe));
        pc.Prefs.OldConnection = false;
        next.OldConnectionSaved(true, false);
        Assert.Contains(log.Seen, l => l.Contains("box was cleared"));
        Assert.Null(pc.Prefs.OldConnectionVersion);
    }

    [Fact]
    public void ABoxTickedByALauncherThatDidNotRecordItsVersionIsClearedOnce()
    {
        using var pc = new Pc();
        pc.Prefs.OldConnection = true; // as an older launcher.json has it
        Assert.Null(pc.Mode().KitReason(pc.Exe));
        Assert.False(pc.Prefs.OldConnection);
    }

    static Func<string, Task<Preflight>> Probes(params Task<Preflight>[] answers)
    {
        var next = 0;
        return _ => answers[Math.Min(next++, answers.Length - 1)];
    }

    static readonly Task<Preflight> Never = new TaskCompletionSource<Preflight>().Task;
    static readonly Task<Preflight> Reached = Task.FromResult(new Preflight(true, "HTTP 200"));

    [Fact]
    public async Task APreflightThatTimesOutIsAskedOnceMoreAndOnlyATimeOutIs()
    {
        // the first request after the launcher opens is slow, the second gets through: direct
        var calls = 0;
        using var slow = new Pc { PreflightWithin = TimeSpan.FromMilliseconds(30) };
        var probe = Probes(Never, Reached);
        slow.Probe = h => { calls++; return probe(h); };
        var plan = await slow.Mode().PlanAsync(slow.Exe);
        Assert.Equal((Host, "reachable: HTTP 200", 2), (plan.Host, plan.Preflight, calls));

        // the probe's own time-out (HttpClient) counts as one too
        using var own = new Pc();
        own.Probe = Probes(Task.FromResult(new Preflight(false, "TaskCanceledException/TimeoutException", true)), Reached);
        Assert.Equal(Host, (await own.Mode().PlanAsync(own.Exe)).Host);

        // two time-outs: the old setup
        calls = 0;
        using var twice = new Pc { PreflightWithin = TimeSpan.FromMilliseconds(30) };
        twice.Probe = h => { calls++; return Never; };
        plan = await twice.Mode().PlanAsync(twice.Exe);
        Assert.Equal((null, DirectMode.Unreachable, "unreachable: TimeoutException", 2), (plan.Host, plan.Why, plan.Preflight, calls));

        // another error is final at once, as before
        calls = 0;
        using var refused = new Pc();
        refused.Probe = h => { calls++; return Task.FromResult(new Preflight(false, "SocketException 10061")); };
        plan = await refused.Mode().PlanAsync(refused.Exe);
        Assert.Equal((null, 1), (plan.Host, calls));
    }

    /// <summary>A game that exited 0 after 8 s: its netlog has only the first line and the WinHTTP connection to the server, no connect request (the shape of a real report).</summary>
    const string NoConnectLine = "08:15:02.100\tLog initialized at local time: TZ(Romance Standard Time) 09:15:02.100 + Bias(-60)min = UTC\n08:15:02.900\tWINHTTP - Connected to server successfully\n";

    [Fact]
    public void AnExitZeroSessionWithNoConnectRequestIsNotMarkedFailed()
    {
        using var pc = new Pc();
        var mode = pc.Mode();
        var netlog = GameLog.Connect(NoConnectLine);
        Assert.Equal((false, (int?)null), netlog);
        var verdict = mode.Ended(0, TimeSpan.FromSeconds(8), netlog);
        Assert.Equal(new(null, "none"), verdict);
        Assert.Null(pc.Prefs.DirectFailed);
        Assert.Null(mode.KitReason(pc.Exe));
        // even a connect request that is there is no failure in a session shorter than the game's connect wait: the player may have closed it
        Assert.Equal(new(null, "netlog connect without answer, under 30 seconds"), mode.Ended(0, TimeSpan.FromSeconds(8), (true, null)));
        Assert.Null(pc.Prefs.DirectFailed);
        // it outlived the wait without an answer: failed
        Assert.Equal(new(false, "netlog connect without answer"), mode.Ended(0, TimeSpan.FromSeconds(31), (true, null)));
        Assert.Equal(T0, pc.Prefs.DirectFailed);
    }

    [Fact]
    public void ANetlogTwoStartsWroteIsReadFromTheLastSessionsFirstLine()
    {
        using var dir = new TempDir("netlog-");
        var start = new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero);
        // the earlier start's connect request and answer are in the file before the last start's first line
        var path = Path.Combine(dir.Path, "100_20260304_1200.netlog");
        File.WriteAllText(path, Netlog(200) + NoConnectLine);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 3, 4, 12, 0, 20, DateTimeKind.Utc));
        Assert.Equal((false, (int?)null), GameLog.Connect(dir.Path, start));
        File.WriteAllText(path, NoConnectLine + Netlog(0));
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 3, 4, 12, 0, 20, DateTimeKind.Utc));
        Assert.Equal((true, (int?)0), GameLog.Connect(dir.Path, start));
    }

    static readonly ConnectResult NameNotResolved = new(0, 12007);

    [Fact]
    public void AFirst12007AfterAReachablePreflightMarksNothingAndASecondOneHolds()
    {
        const string Reachable = "reachable: HTTP 200";
        var log = new GooseCallTests.Lines();
        using var pc = new Pc { Log = log };
        var mode = pc.Mode();
        // still not connected (the old setup starts at once), but no hold
        var first = mode.Ended(0, TimeSpan.FromSeconds(35), (false, null), NameNotResolved, Reachable);
        Assert.Equal(new(false, "game memory status 0, Windows error 12007 (name not resolved)"), first);
        Assert.Null(pc.Prefs.DirectFailed);
        Assert.Null(mode.KitReason(pc.Exe));
        Assert.Contains(log.Seen, l => l.Contains("12007") && l.Contains("stay direct"));
        // a second one within the 24 hours is a failure as any other
        pc.Now = T0 + TimeSpan.FromHours(2);
        Assert.False(mode.Ended(0, TimeSpan.FromSeconds(35), (false, null), NameNotResolved, Reachable).Connected);
        Assert.Equal(pc.Now, pc.Prefs.DirectFailed);
        Assert.Equal("the last direct start could not connect", mode.KitReason(pc.Exe));

        // past the window the next one is a first again; a session that lasted clears the record
        using var later = new Pc();
        var m = later.Mode();
        m.Ended(0, TimeSpan.FromSeconds(35), null, NameNotResolved, Reachable);
        later.Now = T0 + DirectMode.FailedKept;
        m.Ended(0, TimeSpan.FromSeconds(35), null, NameNotResolved, Reachable);
        Assert.Null(later.Prefs.DirectFailed);
        m.Ended(0, TimeSpan.FromMinutes(6), (true, 200));
        Assert.Null(later.Prefs.DirectNameLookup);

        // no hold-free pass without a reachable pre-flight, nor for another error
        foreach (var (read, preflight) in new (ConnectResult, string?)[] { (NameNotResolved, null), (NameNotResolved, "unreachable: TimeoutException"), (new(0, 12029), Reachable) })
        {
            using var other = new Pc();
            Assert.False(other.Mode().Ended(0, TimeSpan.FromSeconds(35), null, read, preflight).Connected);
            Assert.Equal(T0, other.Prefs.DirectFailed);
        }
    }

    [Fact]
    public async Task ASingle12007StartsAgainWithTheKitAndTheNextStartIsDirect()
    {
        using var pc = new Pc { Probe = _ => Reached };
        pc.Direct = () => new(new GameConnectTests.Fake(0, 12007).Game());
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        await b.WhenGameExitsAsync();
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        Assert.Null(pc.Prefs.DirectFailed);
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "kit", "direct:" + Host], pc.Starts);
        await b.WhenGameExitsAsync();
        // the second one within the day holds
        Assert.Equal(["direct:" + Host, "kit", "direct:" + Host, "kit"], pc.Starts);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
    }

    static HttpClient Reply(HttpStatusCode code, string body) => new(new Stub(code, body)) { BaseAddress = new("https://server.example.test") };

    sealed class Stub(HttpStatusCode code, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
    }
}
