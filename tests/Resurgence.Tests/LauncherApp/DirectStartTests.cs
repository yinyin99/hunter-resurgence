using System.IO.Compression;
using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Launcher;
using Resurgence.Services;
using Resurgence.Services.Mocks;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The direct connection (docs/launcher.md#direct-connection), the only way the game starts: the decision at each start, its refusals, the remote switch and a game that could not connect.</summary>
public class DirectStartTests
{
    const string Canonical = "game.example.test", Host = "play.example.test";
    static readonly MockLauncherBridge Rest = new(NullLogger<MockLauncherBridge>.Instance);

    /// <summary>A PC with the known exe and the server's name announced; what each start did is in <see cref="Starts"/>.</summary>
    sealed class Pc : IDisposable
    {
        readonly TempDir dir = new("direct-");
        public readonly Prefs Prefs = new() { DirectHost = Host };
        public string? Sha = LogLock.Known.ExeSha256;
        public string? Canonical = DirectStartTests.Canonical;
        public bool Steam;
        /// <summary>The fresh read of the server's switch at each start; null: none.</summary>
        public Func<Task<bool>>? Read;
        /// <summary>"plain" or "direct:&lt;name&gt;" for each start.</summary>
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
        public DirectMode Mode() => new(Prefs, () => { }, Canonical, _ => Sha, read: Read);

        public LauncherBridge Bridge(ProblemReporter? reports = null, TimeSpan? earlyWithin = null, InstallChecks? checks = null) => new(() => new(dir.Path, Exe), Rest, _ => false,
            i => { Starts.Add("plain"); Args.Add(i.Arguments); return Exited(0); }, LauncherFakes.Signed, null, poll: TimeSpan.FromMilliseconds(1), history: History, reports: reports, startWithSteam: () => Steam,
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

    // no hosts block sends the game's crash reports anywhere but to the original third-party service any more: the reporter is always off
    [Fact]
    public void EveryStartTurnsTheCrashReporterOff()
    {
        using var pc = new Pc();
        Assert.True(pc.Bridge().StartGame("srv://x").Ok);
        Assert.StartsWith(LauncherBridge.NoCrashReports + " /connect:srv://x ", pc.Args[^1]);
        Assert.StartsWith(LauncherBridge.NoCrashReports + " /connect:", LauncherBridge.Arguments("srv://y", 1, true));
    }

    [Fact]
    public async Task ARefusedHostPatchFailsTheStartAndSendsAReport()
    {
        using var pc = new Pc { Direct = () => new(null, "the game's built-in host name is not game_web_host") };
        var b = pc.Bridge(pc.Reports());
        Assert.Equal("Launch.Unsupported", b.StartGame("srv://x").Error);
        Assert.Equal(["direct:" + Host], pc.Starts); // nothing else is started
        var run = Assert.Single(pc.History.Load());
        Assert.Equal(("direct", "refused: the game's built-in host name is not game_web_host", false), (run.Connection, run.HostPatch, run.WindowSeen));
        Assert.Contains("\"trigger\": \"patch\"", await pc.SentReport());
        // the next start tries again, directly
        Assert.Equal("Launch.Unsupported", b.StartGame("srv://x").Error);
        Assert.Equal(["direct:" + Host, "direct:" + Host], pc.Starts);
    }

    [Fact]
    public void ARefusedRetryWithoutSteamFailsTheStartToo()
    {
        // the Steam start quits with 16010; its retry without Steam is refused by the host patch
        var tries = new Queue<GameStart>([new(Exited(16010)), new(null, "place 3 holds other values")]);
        using var pc = new Pc { Steam = true, Direct = tries.Dequeue };
        Assert.Equal("Launch.Unsupported", pc.Bridge().StartGame("srv://x").Error);
        Assert.Equal(["direct:" + Host, "direct:" + Host], pc.Starts);
        Assert.DoesNotContain("/steam", pc.Args[^1]);
    }

    [Theory]
    [InlineData(null, Canonical)] // the server announces no name
    [InlineData("Play.example.test", Canonical)] // a name the game cannot be pointed at
    [InlineData("dev.example.test", Canonical)]
    [InlineData("play.example.test/path", Canonical)]
    [InlineData(Host, null)] // settings.json has no game_web_host
    public void WithoutAUsableNameTheStartFailsAndNothingStarts(string? announced, string? canonical)
    {
        using var pc = new Pc { Canonical = canonical };
        pc.Prefs.DirectHost = announced;
        Assert.Equal("Launch.NoDirect", pc.Bridge().StartGame("srv://x").Error);
        Assert.Empty(pc.Starts);
        Assert.Empty(pc.History.Load());
        Assert.Equal(announced, pc.Mode().Describe(pc.Exe).Host); // the report still names what the server sent
    }

    [Fact]
    public async Task AnUnknownExeFailsWithItsTextStartsNothingAndSendsAReport()
    {
        using var unknown = new Pc { Sha = new string('0', 64) };
        Assert.Equal("Launch.UnknownGame", unknown.Bridge(unknown.Reports()).StartGame("srv://x").Error);
        Assert.Empty(unknown.Starts);
        Assert.Contains("\"trigger\": \"patch\"", await unknown.SentReport());
        using var unreadable = new Pc { Sha = null };
        Assert.Equal("Launch.UnknownGame", unreadable.Bridge().StartGame("srv://x").Error);
        Assert.Equal(new Connection("none", "not the known exe", Host, null), unreadable.Mode().Describe(unreadable.Exe));
    }

    // an install check's block (the game's files) is said first, with its own fix
    [Fact]
    public void AnInstallCheckBlockComesFirst()
    {
        using var pc = new Pc { Sha = null };
        File.Delete(Path.Combine(pc.Folder, "game", "archives", "pc3.arc"));
        var checks = new InstallChecks(() => new(pc.Folder, pc.Exe), "1", () => Task.FromResult<long?>(null), () => true, _ => false, blocks: () => []);
        Assert.Equal("Check.Files.Missing", pc.Bridge(checks: checks).StartGame("srv://x").Error);
    }

    [Fact]
    public async Task AGameThatCouldNotConnectSaysWhetherTheServerAnswersAndTheNextStartIsDirectAgain()
    {
        var answers = true;
        using var pc = new Pc { Direct = () => new(Exited(DirectMode.CouldNotConnect)), Read = () => Task.FromResult(answers) };
        var b = pc.Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.True(exit!.Early);
        Assert.Equal("online", exit.Direct);
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host, "direct:" + Host], pc.Starts);
        answers = false;
        Assert.Equal("offline", (await b.WhenGameExitsAsync())!.Direct);
    }

    [Fact]
    public async Task ASlowCouldNotConnectExitOpensTheDialogToo()
    {
        using var pc = new Pc { Direct = () => new(Exited(DirectMode.CouldNotConnect)) };
        var b = pc.Bridge(earlyWithin: TimeSpan.Zero); // the exit comes after the early window
        Assert.True(b.StartGame("srv://x").Ok);
        var exit = await b.WhenGameExitsAsync();
        Assert.False(exit!.Early);
        Assert.Equal("online", exit.Direct);
    }

    [Fact]
    public void OnlyACouldNotConnectExitWithinFiveMinutesIsOne()
    {
        Assert.True(DirectMode.CouldNot(DirectMode.CouldNotConnect, TimeSpan.FromSeconds(40))); // the game's connect and receive time-outs are 30 and 60 s
        Assert.False(DirectMode.CouldNot(DirectMode.CouldNotConnect, TimeSpan.FromMinutes(6))); // a session that lasted: the connection worked
        Assert.False(DirectMode.CouldNot(0, TimeSpan.FromSeconds(40)));
        Assert.False(DirectMode.CouldNot(null, TimeSpan.FromSeconds(40)));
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
        announced = null; // the operator turns it off: the very next start fails
        Assert.Equal("Launch.NoDirect", b.StartGame("srv://x").Error);
        Assert.Equal(2, reads);
        Assert.Equal(["direct:" + Host], pc.Starts);

        // a server that does not answer: the saved name is used
        using var down = new Pc { Read = () => throw new HttpRequestException("no route") };
        Assert.True(down.Bridge().StartGame("srv://x").Ok);
        Assert.Equal(["direct:" + Host], down.Starts);
    }

    [Fact]
    public async Task TheServerAnnouncesTheNameAnAnswerWithoutItTurnsItOffAndNoAnswerKeepsTheSavedOne()
    {
        using var pc = new Pc();
        var mode = pc.Mode();
        pc.Prefs.DirectHost = null;
        Assert.Equal<long?>(7, await InstallChecks.FetchBuild(Reply(HttpStatusCode.OK, "{\"build\": 7, \"direct_host\": \"" + Host + "\"}"), direct: mode));
        Assert.Equal(Host, mode.Announced);
        Assert.Null(mode.Refusal(pc.Exe));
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
        Assert.Equal(("the server does not announce it", "Launch.NoDirect"), mode.Refusal(pc.Exe)!.Value);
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

    // the old setup's code is gone: nothing in the launcher can start the forwarder, write the hosts block or make a certificate
    [Fact]
    public void TheLauncherHasNoForwarderHostsWriterOrCertificateAuthority()
    {
        var launcher = typeof(LauncherBridge).Assembly;
        Assert.DoesNotContain(launcher.GetTypes(), t => t.Name is "Forwarder" or "Hosts" or "Pki" or "LauncherKit" or "KitSettings" or "Kit");
        Assert.DoesNotContain(launcher.GetReferencedAssemblies(), a => a.Name!.StartsWith("Microsoft.AspNetCore.Server.Kestrel", StringComparison.Ordinal));
    }

    static HttpClient Reply(HttpStatusCode code, string body) => new(new Stub(code, body)) { BaseAddress = new("https://server.example.test") };

    sealed class Stub(HttpStatusCode code, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
    }
}
