using System.Diagnostics;
using System.IO.Compression;
using System.Net;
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
        /// <summary>"kit" or "direct:&lt;name&gt;" for each start.</summary>
        public readonly List<string> Starts = [];
        /// <summary>The game's arguments of each start.</summary>
        public readonly List<string> Args = [];
        public Func<GameStart> Direct = () => new(Exited(0));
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
        }

        public string Folder => dir.Path;
        public DirectMode Mode() => new(Prefs, () => { }, Version, Canonical, () => Kit, _ => Sha, () => Now, () => HostsBlock, read: Read);

        public LauncherBridge Bridge(ProblemReporter? reports = null, TimeSpan? earlyWithin = null, InstallChecks? checks = null) => new(() => new(dir.Path, Exe), Rest, _ => false,
            i => { Starts.Add("kit"); Args.Add(i.Arguments); return Exited(0); }, LauncherFakes.Signed, null, poll: TimeSpan.FromMilliseconds(1), history: History, reports: reports, startWithSteam: () => Steam,
            direct: Mode(), earlyWithin: earlyWithin, checks: checks, startDirect: (i, host) => { Starts.Add("direct:" + host); Args.Add(i.Arguments); return Direct(); });

        /// <summary>A problem reporter that sends by itself (consent auto) into this PC's folder.</summary>
        public ProblemReporter Reports()
        {
            Prefs.ReportConsent = "auto";
            var diagnostics = new Diagnostics(() => new(dir.Path, Exe), [], "1.0.0", History.Load, ReportsFolder, () => [], () => [], () => [], _ => [], dumps: _ => [], popups: _ => []);
            return new(diagnostics, Prefs, () => { });
        }

        public string ReportsFolder => Path.Combine(dir.Path, "reports");

        /// <summary>The report.json of the first report built, waiting for it: the bridge builds it off the start's thread.</summary>
        public async Task<string> SentReport()
        {
            string? zip = null;
            for (var i = 0; i < 1000 && (zip = Directory.Exists(ReportsFolder) ? Directory.GetFiles(ReportsFolder, "*.zip").FirstOrDefault() : null) is null; i++) await Task.Delay(10);
            using var z = ZipFile.OpenRead(zip!);
            using var json = new StreamReader(z.GetEntry("report.json")!.Open());
            return json.ReadToEnd();
        }

        public void Dispose() => dir.Dispose();
    }

    /// <summary>A game that has exited with <paramref name="code"/> after showing a window.</summary>
    static GameProcess Exited(int code) => new(() => true, () => code);

    [Fact]
    public async Task ADirectStartWithoutTheHostsBlockTurnsTheCrashReporterOff()
    {
        using var pc = new Pc { HostsBlock = false };
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.StartsWith(LauncherBridge.NoCrashReports + " /connect:srv://x ", pc.Args[^1]);
        await b.WhenGameExitsAsync();
        Assert.True(pc.History.Load()[^1].CrashReporterOff);

        // with the block in place its reports reach the server through the forwarder: kept
        pc.HostsBlock = true;
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.StartsWith("/connect:srv://x ", pc.Args[^1]);
        await b.WhenGameExitsAsync();
        Assert.False(pc.History.Load()[^1].CrashReporterOff);

        // a kit start never changes it, block or not
        pc.HostsBlock = false;
        pc.Prefs.OldConnection = true;
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "direct:" + Host, "kit"], pc.Starts);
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
        pref.Prefs.OldConnection = true;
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
    public async Task AnEarlyCouldNotConnectExitSendsTheNextStartToTheKit()
    {
        using var pc = new Pc { Direct = () => new(Exited(DirectMode.CouldNotConnect)) };
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.True(exit!.Early);
        Assert.Equal("kit", exit.Direct);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "kit"], pc.Starts);
        // a kit start's exit marks nothing
        Assert.Null((await b.WhenGameExitsAsync())!.Direct);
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
        Assert.True(mode.Ended(DirectMode.CouldNotConnect, TimeSpan.FromSeconds(40))); // a slow connect failure (the game's connect and receive time-outs are 30 and 60 s) marks it too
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
        Assert.False(mode.Ended(0, TimeSpan.FromMinutes(4)));
        Assert.NotNull(mode.KitReason(pc.Exe));
        Assert.False(mode.Ended(0, TimeSpan.FromMinutes(6)));
        Assert.Null(mode.KitReason(pc.Exe));
        // the could-not-connect code after a session that lasted is no failure of the connection: it clears the mark
        mode.Fail();
        Assert.False(mode.Ended(DirectMode.CouldNotConnect, TimeSpan.FromMinutes(6)));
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
        Assert.True(mode.Ended(DirectMode.CouldNotConnect, TimeSpan.FromSeconds(3)));
        pc.Now = T0 + TimeSpan.FromHours(25) + TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1);
        Assert.NotNull(mode.KitReason(pc.Exe));
        pc.Now = T0 + TimeSpan.FromHours(25) + TimeSpan.FromDays(7);
        Assert.Null(mode.KitReason(pc.Exe));
        // a session that lasted resets the count: the next failure holds 24 hours again
        Assert.False(mode.Ended(0, TimeSpan.FromMinutes(6)));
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
    public async Task ASlowCouldNotConnectExitMarksTheFailureAndTheDialogSaysSo()
    {
        using var pc = new Pc { Direct = () => new(Exited(DirectMode.CouldNotConnect)) };
        var b = pc.Bridge(earlyWithin: TimeSpan.Zero); // the exit comes after the early window
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.False(exit!.Early);
        Assert.Equal("kit", exit.Direct);
        Assert.Equal(T0, pc.Prefs.DirectFailed);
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

    static HttpClient Reply(HttpStatusCode code, string body) => new(new Stub(code, body)) { BaseAddress = new("https://server.example.test") };

    sealed class Stub(HttpStatusCode code, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
    }
}
