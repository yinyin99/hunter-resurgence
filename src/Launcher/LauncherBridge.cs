using System.Diagnostics;
using System.Net.Http;
using Microsoft.Extensions.Logging;
using Resurgence.Services;
using Resurgence.Services.Mocks;

namespace Resurgence.Launcher;

/// <summary>The launcher's bridge: StartGame, the install check, the folder buttons and the cache buttons are real, the rest is still the mock's.</summary>
/// <param name="appData">%APPDATA%; the game's cache is under its product folder.</param>
/// <param name="pictures">The Pictures folder; the game's screenshots are under its product folder.</param>
/// <param name="clearBrowser">Clears the launcher's own browser cache.</param>
/// <param name="start">Starts the client; null when it does not start.</param>
/// <param name="steam">What a start asks of Steam (docs/launcher.md, "Starting the game").</param>
/// <param name="poll">The step of every wait: for the game to appear, for Steam to sign in, for the client to quit.</param>
/// <param name="steamWait">How long a start waits for a Steam that is installed but has nobody signed in (20 s).</param>
/// <param name="quitWithin">How long a start with Steam is watched for the client to quit at once (5 s).</param>
/// <param name="earlyWithin">A game that ends within this long of its start closed right away (20 s).</param>
/// <param name="routerWithin">A game that ends within this long of its start can have been closed during the router search (<see cref="GameExit.Router"/>, 60 s).</param>
/// <param name="runInstaller">Runs one redistributable with its switches and completes when it is done (Windows asks for its rights); null: the mock's.</param>
/// <param name="clock">The PC's clock against the server's; an early exit 0 names the clock only when it is off (<see cref="GameExit.ClockAhead"/>). Null: never.</param>
/// <param name="processes">The client's processes with their main windows; null: none is known to have a window.</param>
/// <param name="bringToFront">Shows a client window over the others.</param>
/// <param name="stopClient">Closes the client and stops it when it stays (<see cref="GameFiles.StopClientAsync"/>); true: Windows refused to end it (access denied). Null: nothing is closed.</param>
/// <param name="startWithSteam">The Game settings' box "Start the game using Steam"; false: every start goes without Steam. Null: checked.</param>
/// <param name="memoryEvery">How often the watch logs the running game's memory (<see cref="GameMemory"/>); 30 s when null.</param>
/// <param name="display">Before a start (<c>/steam</c> or not): writes the graphics file for the display mode (<see cref="GameSettingsService.PrepareStart"/>); true when the game's window is to be made borderless.</param>
/// <param name="direct">Decides at each start whether it is direct or uses the player kit (docs/launcher.md#direct-connection); null: every start uses the kit, as <paramref name="start"/>.</param>
/// <param name="startDirect">Starts the known exe directly, pointed at the given name (<see cref="GameProcess.StartDirect"/>); null: no direct start.</param>
/// <param name="lodgeClearWithin">How long the start of the player kit's replacement waits for the server to take the clearing of the join's lodge flag (<see cref="LodgePatchesChanged"/>); 5 seconds.</param>
/// <param name="retryWithin">A direct run that did not connect is started again with the kit only when it ended within this long of its start (<see cref="DirectMode.Lasting"/>, 5 minutes: the launch token lasts 15).</param>
/// <param name="leftOverWithin">How long a start waits for a client without a window to exit before it is a left-over copy (20 s; <see cref="WaitForPrevious"/>).</param>
/// <param name="noWindowWithin">A game started without Steam that shows no window this long after its start is ended by the watch (<see cref="NoWindowWithin"/>, 60 s); the game's window is normally there within seconds.</param>
/// <param name="connectEvery">The wait between two reads of a direct start's game for its connect result; null: <see cref="GameConnect"/>'s own (50 ms for the first 15 s, then 250 ms).</param>
/// <param name="winHttp">The PC's WinHTTP setup, recorded for a direct session that did not connect (<see cref="WinHttpSetup.Describe"/>); null: not recorded.</param>
/// <param name="availableMemory">The physical memory Windows has available now, in bytes (<see cref="GameMemory.AvailablePhysical"/>); null when unknown or not asked. Below <see cref="GameMemory.StartNeeds"/> a start is refused (<c>Launch.LowMemory</c>): the game quits by itself at once.</param>
/// <param name="movedFiles">The folder of the backups of files moved out of the game folder (<see cref="GameFolderMods.RootNextTo"/>); null: the mock's.</param>
/// <param name="endCrashed">Given the ids of client processes without a window, ends those that Windows' error-reporting window (<c>WerFault.exe -p &lt;id&gt;</c>) holds alive, a crashed game, and the window (<see cref="GameFiles.EndHeldByErrorReportingAsync"/>), and returns their ids; empty when none is held. Null: none is ended.</param>
/// <param name="modsWithin">An abort (exit code 3221226505) within this long of the start, with files in the game folder a clean install does not have, is cause <c>mods</c> (<see cref="ModsWithin"/>, 60 s).</param>
/// <param name="prefs">The launcher's choices: the answer to the "Extra files" dialog and the files it is not asked again for (<see cref="Prefs.ModsAnswer"/>, <see cref="Prefs.ModsIgnored"/>); null: the mock's.</param>
/// <param name="savePrefs">Writes <paramref name="prefs"/> to launcher.json.</param>
/// <param name="legacyDue">After a session of a game this launcher started (its connection, how long it ran): whether the removal of the old connection setup is offered now (<see cref="LegacyCleanup.Due"/>, <see cref="GameExit.LegacyCleanup"/>); null: never.</param>
public sealed class LauncherBridge(Func<GameInstall?> install, ILauncherBridge rest, Func<string, bool> isRunning, Func<ProcessStartInfo, GameProcess?> start, SteamProbes steam, string? steamAppId, Func<bool>? restart = null, TimeSpan? poll = null, TimeSpan? appearWithin = null,
    Func<string, GameProcess?>? find = null, RunHistory? history = null, ProblemReporter? reports = null, Action<string>? openFolder = null, Action<string>? showFile = null, string? appData = null, string? pictures = null, Func<Task>? clearBrowser = null,
    Func<GameInstallInfo>? gameInstall = null, Func<Result>? chooseFolder = null, Action? useAutomatic = null, InstallChecks? checks = null, TimeSpan? steamWait = null, TimeSpan? quitWithin = null,
    Settings? settings = null, ILogger? log = null, TimeSpan? earlyWithin = null, Func<string, string, Task>? runInstaller = null, ServerClock? clock = null,
    Func<string, IReadOnlyList<ClientProcess>>? processes = null, Action<nint>? bringToFront = null, Func<string?, TimeSpan, Task<bool>>? stopClient = null, Func<bool, (bool Borderless, string? Error)>? display = null, Func<bool>? startWithSteam = null, TimeSpan? memoryEvery = null, Action? detectGame = null,
    DirectMode? direct = null, Func<ProcessStartInfo, string, GameStart>? startDirect = null, TimeSpan? retryWithin = null, TimeSpan? connectEvery = null, Func<string>? winHttp = null, TimeSpan? leftOverWithin = null, TimeSpan? noWindowWithin = null, TimeSpan? routerWithin = null, Func<long?>? availableMemory = null,
    string? movedFiles = null, TimeSpan? modsWithin = null, Func<IReadOnlyCollection<int>, IReadOnlyList<int>>? endCrashed = null, TimeSpan? lodgeClearWithin = null, Prefs? prefs = null, Action? savePrefs = null, Func<string?, TimeSpan, bool>? legacyDue = null) : ILauncherBridge
{
    /// <param name="cookie">The community server's session; registered only with <c>server_url</c>.</param>
    public LauncherBridge(LauncherEnv env, ILogger<MockLauncherBridge> log, ILogger<LauncherBridge> bridgeLog, LauncherUpdater? updater = null, ServerCookie? cookie = null) : this(() => env.Install, new MockLauncherBridge(log),
        GameFiles.ClientRunning, info => GameProcess.Start(info, bridgeLog), SteamProbes.Real, env.Settings.SteamAppId, updater is null ? null : updater.ApplyAndRestart,
        find: GameProcess.Find, history: new RunHistory(RunHistory.PathNextTo(env.PrefsPath), bridgeLog), reports: Reporter(env, cookie), openFolder: LauncherEnv.OpenFolder, showFile: LauncherEnv.ShowFile, appData: GameFiles.AppData,
        pictures: Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), clearBrowser: MainWindow.ClearBrowserCache,
        gameInstall: () => env.GameInstallInfo, chooseFolder: () => env.ChooseGameFolder(env.PickFolder), useAutomatic: env.UseAutomaticGameFolder, checks: env.Checks, settings: env.Settings, log: bridgeLog, runInstaller: RunInstaller, clock: env.Clock,
        processes: GameFiles.ClientProcesses, bringToFront: GameProcess.BringToFront, stopClient: (exe, grace) => GameFiles.StopClientAsync(exe, grace, bridgeLog),
        display: new GameSettingsService(env.Settings, env.Prefs, GameFiles.AppData, env.Save, clientExe: () => env.Install?.ClientExe, compat: Microsoft.Win32.Registry.CurrentUser, machineCompat: Microsoft.Win32.Registry.LocalMachine, log: bridgeLog).PrepareStart, startWithSteam: () => env.Prefs.StartWithSteam, detectGame: env.Detect,
        direct: env.Direct, startDirect: (info, host) => GameProcess.StartDirect(info, env.Settings.GameWebHost!, host, env.Prefs.Compression, bridgeLog), winHttp: WinHttpSetup.Describe, availableMemory: GameMemory.AvailablePhysical,
        movedFiles: GameFolderMods.RootNextTo(env.PrefsPath), endCrashed: ids => GameFiles.EndHeldByErrorReportingAsync(ids, TimeSpan.FromSeconds(3), bridgeLog).GetAwaiter().GetResult(), prefs: env.Prefs, savePrefs: env.Save, legacyDue: env.Legacy.Due)
    { }

    static ProblemReporter Reporter(LauncherEnv env, ServerCookie? cookie)
    {
        var history = new RunHistory(RunHistory.PathNextTo(env.PrefsPath), env.Log);
        // the graphics and options files the Game settings dialog edits (GameSettingsService)
        var settings = new[] { env.Settings.GraphicsFile, env.Settings.GraphicsFileNoSteam, env.Settings.OptionsFile }.OfType<string>().Select(f => Path.Combine(GameFiles.AppData, f)).ToList();
        var http = env.Settings.ServerUrl is { } server ? LauncherServices.ServerClient(server, TimeSpan.FromMinutes(2)) : null;
        // Build runs off the UI thread (ProblemReporter.BuildAsync), so waiting for the checks is fine here
        return new(new Diagnostics(() => env.Install, settings, env.Version, history.Load, installChecks: () => env.Checks.RunAsync(false).GetAwaiter().GetResult(), launcherLog: LauncherLog.Default.FilePath,
            connection: () => env.Install is { } g ? env.Direct.Describe(g.ClientExe) : null, clockOffset: () => env.Clock.Offset,
            movedFiles: () => GameFolderMods.Newest(GameFolderMods.RootNextTo(env.PrefsPath), env.Install is { } g ? Path.GetDirectoryName(g.ClientExe) : null), modsAnswer: () => env.Prefs.ModsAnswer,
            webView2: () => Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString()), env.Prefs, env.Save, http, cookie);
    }

    /// <summary>The last game start this watcher saw; null before any.</summary>
    public GameRun? LastRun { get; private set; }

    /// <summary>The client's arguments: the switch that turns the game's crash reporter off when asked (<see cref="NoCrashReports"/>), the switches for the game's browser (<see cref="BrowserSwitches"/>; the game's own parser reads only the tokens that start with <c>/</c>, its browser the ones that start with <c>--</c>), the server, a random number with bit 128 clear, and <c>/steam</c> when the game starts with Steam.</summary>
    public static string Arguments(string url, int param, bool steam, bool noCrashReports = false) => $"{(noCrashReports ? NoCrashReports + " " : "")}{BrowserSwitches} /connect:{url} /param:{param & int.MaxValue & ~128}{(steam ? " /steam" : "")}";

    /// <summary>The command-line switch the game's crash reporter checks: with it the reporter never starts.</summary>
    public const string NoCrashReports = "-nosentry";

    /// <summary>Chromium switches for the game's embedded browser: four that ask it not to run its background services and <c>--no-pings</c> (issue #1132; whether its requests to Google stop was not shown), and <c>--disable-quic</c> (issue #1324):
    /// the in-game pages come through the server's CDN, which offers HTTP/3 (QUIC, over UDP); with it a path that drops or delays UDP is suspected of holding a page's load for seconds (the black screen) and ending it as failed (the game's "Error!" page). Not proven; without QUIC the browser uses TCP.</summary>
    public const string BrowserSwitches = "--disable-background-networking --disable-component-update --disable-sync --disable-client-side-phishing-detection --no-pings --disable-quic";

    public bool IsSteam => rest.IsSteam;
    public bool JoinsLodges => lodges;
    volatile bool lodges;
    public event Func<string, bool, Task>? LodgePatchesChanged;

    /// <summary>Tells the join's lodge flag to whoever listens and waits for it, up to <c>lodgeClearWithin</c>. ponytail: a server that does not answer in time does not stop the start (it is logged); a server that is down cannot be connected to by the game either.</summary>
    async Task TellLodgePatchesAsync(string url, bool ok)
    {
        if (LodgePatchesChanged is not { } told) return;
        try { await told(url, ok).WaitAsync(lodgeClearWithin ?? TimeSpan.FromSeconds(5)); }
        catch (TimeoutException) { log?.LogWarning("The server did not take the lodge flag ({Ok}) in time, the game is started anyway", ok); }
    }
    public GameInstallInfo GameInstall => gameInstall?.Invoke() ?? rest.GameInstall;
    public bool SteamInstalled => steam.Installed();
    public void DetectGame() => detectGame?.Invoke();
    bool opened;
    /// <summary>All twelve checks; the game-running check only on the first call (the launcher's own start is what runs the game afterwards).</summary>
    public Task<IReadOnlyList<InstallCheck>> CheckInstallAsync()
    {
        if (checks is null) return rest.CheckInstallAsync();
        var opening = !opened;
        opened = true;
        return checks.RunAsync(opening);
    }
    public Result FixDisplay() => checks?.FixDisplay() ?? rest.FixDisplay();

    public Result ChooseGameFolder() => chooseFolder?.Invoke() ?? rest.ChooseGameFolder();
    public void UseAutomaticGameFolder() { if (useAutomatic is null) rest.UseAutomaticGameFolder(); else useAutomatic(); }
    /// <summary>
    /// game: the game folder; logs: the client's folder, where the game writes its logs (the exe's own folder); screenshots: <c>Pictures\&lt;product&gt;\Screenshots</c>, or when the game
    /// has made none yet, the nearest folder above it that exists. A folder that does not exist (and no game found) is <c>Settings.NoFolder</c>.
    /// </summary>
    public Result OpenFolder(string kind)
    {
        if (install() is not { } g || openFolder is null || pictures is null) return Result.Fail("Settings.NoFolder");
        var shots = Path.Combine(pictures, Product(g));
        var dir = kind switch
        {
            "game" => g.Folder,
            "logs" => Path.GetDirectoryName(g.ClientExe),
            "screenshots" => new[] { Path.Combine(shots, "Screenshots"), shots, Path.GetDirectoryName(shots) }.FirstOrDefault(Directory.Exists),
            _ => null,
        };
        if (dir is null || !Directory.Exists(dir)) return Result.Fail("Settings.NoFolder");
        openFolder(dir);
        return Result.Success;
    }

    /// <summary>Shows a file in Explorer; <c>Report.ErrShow</c> when it is gone or Windows refuses.</summary>
    public Result ShowFile(string path)
    {
        if (showFile is null) return rest.ShowFile(path);
        if (!File.Exists(path)) return Result.Fail("Report.ErrShow");
        try { showFile(path); return Result.Success; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return Result.Fail("Report.ErrShow"); }
    }

    /// <summary>The game's per-user folder in %APPDATA% and Pictures is named like its exe without the extension.</summary>
    static string Product(GameInstall g) => Path.GetFileNameWithoutExtension(g.ClientExe);

    // the client's browser keeps its profile in cache\ (or cache_local, cache_dev, cache_beta by the server it connects to); in it, the cache folders hold files only the browser can rebuild.
    // Cookies, local storage and settings live in other folders of the profile and stay.
    static readonly string[] CacheRoots = ["cache", "cache_local", "cache_dev", "cache_beta"];
    static readonly string[] CacheFolders = ["Cache", "Code Cache", "GPUCache", "DawnGraphiteCache", "DawnWebGPUCache", "GrShaderCache", "ShaderCache", "GraphiteDawnCache"];

    /// <summary>
    /// game: deletes the cache folders of the game's browser (never cookies, local storage or settings); refused while the game runs (<c>Settings.CacheGameRunning</c>), and
    /// <c>Settings.CacheFailed</c> when a folder could not be deleted (the rest is still cleared). launcher: the launcher's own browser clears its disk and cache storage while running (cookies and
    /// local storage stay); ponytail: not awaited (the bridge is synchronous and runs on the UI thread), so a failure there is not reported.
    /// </summary>
    public Result ClearCache(string kind)
    {
        if (kind == "launcher")
        {
            if (clearBrowser is null) return Result.Fail("Settings.CacheFailed");
            _ = ClearBrowser(clearBrowser);
            return Result.Success;
        }
        if (kind != "game" || appData is null) return Result.Fail("Settings.CacheFailed");
        if (install() is not { } g) return Result.Fail("Settings.NoFolder");
        if (isRunning(g.ClientExe)) return Result.Fail("Settings.CacheGameRunning");
        var failed = false;
        foreach (var root in CacheRoots)
            foreach (var profile in new[] { "", "Default" })
                foreach (var name in CacheFolders)
                {
                    var dir = Path.Combine(appData, Product(g), root, profile, name);
                    try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed = true; }
                }
        return failed ? Result.Fail("Settings.CacheFailed") : Result.Success;
    }

    static async Task ClearBrowser(Func<Task> clear)
    {
        try { await clear(); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }

    /// <summary>
    /// Opens an <c>https://</c> or <c>steam://</c> address with Windows (the browser, Steam), or exactly <c>windowsdefender://appbrowser</c> (Windows Security's app control page); any other address is ignored, and so is a failure to open. The text <c>{steam_app_id}</c> in the address is replaced by
    /// <c>steam_app_id</c> of settings.json (an address that names it without one is ignored): the id is configuration, not code.
    /// </summary>
    public void OpenExternal(string url)
    {
        if (openFolder is null) { rest.OpenExternal(url); return; }
        const string Id = "{steam_app_id}";
        if (url.Contains(Id, StringComparison.Ordinal)) url = steamAppId is null ? "" : url.Replace(Id, steamAppId, StringComparison.Ordinal);
        Uri? u = null;
        if (url != AppControl && (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme is not ("https" or "steam"))) return;
        try { openFolder(u?.AbsoluteUri ?? url); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    /// <summary>The game folder the files are moved out of and back into: the folder of the game's exe.</summary>
    string? GameDir => install() is { } g ? Path.GetDirectoryName(g.ClientExe) : null;

    // only a folder of the clean list's build (GameFolderMods.Judges): another build's own DLLs are never moved
    public FileMove MoveModFiles() => movedFiles is null ? rest.MoveModFiles()
        : install() is { } g && GameFolderMods.Judges(g.ClientExe, startBuild) ? Guard(() => GameFolderMods.Move(Path.GetDirectoryName(g.ClientExe)!, movedFiles, DateTimeOffset.Now, log)) : new(false, "Mods.None");
    public FileMove RestoreModFiles() => movedFiles is null ? rest.RestoreModFiles() : GameDir is { } dir ? Guard(() => GameFolderMods.Restore(dir, movedFiles, log)) : new(false, "Settings.NoFolder");
    public MovedFiles? MovedFiles => movedFiles is null ? rest.MovedFiles : GameFolderMods.Newest(movedFiles, GameDir);

    // #1342: what ModsAtPlay offered, kept for the answer: the files' key (names and sizes) and names
    (string Key, IReadOnlyList<string> Names)? offered;

    public ModFiles? ModsAtPlay()
    {
        if (movedFiles is null || prefs is null) return rest.ModsAtPlay();
        offered = null;
        if (install() is not { } g || FindMods(g) is not { Extra.Count: > 0 } mods) return null;
        string key;
        try { key = GameFolderMods.Key(Path.GetDirectoryName(g.ClientExe)!, mods.Extra); }
        catch (IOException) { return null; } // a file went between the listing and its size: the start goes on
        if (key == prefs.ModsIgnored)
        {
            log?.LogInformation("Play with extra files in the game folder ({Files}): not asked, the player chose not to be asked again for these files", string.Join(", ", mods.Extra));
            return null;
        }
        offered = (key, mods.Extra);
        return new(mods.Extra, []); // a changed game DLL is not moved and does not ask (Steam's verify puts it right)
    }

    public void ModsAnswered(bool moved, bool dontAsk)
    {
        if (movedFiles is null || prefs is null) { rest.ModsAnswered(moved, dontAsk); return; }
        Record(moved ? "moved them out of the game folder" : dontAsk ? "started anyway, not asking again for these files" : "started anyway", !moved && dontAsk);
    }

    public void ModsClosed()
    {
        if (movedFiles is null || prefs is null) { rest.ModsClosed(); return; }
        Record("closed the dialog, the game did not start", false);
    }

    // the answer of the last offer: launcher.log, the report's line and, for "Don't ask again", the set
    void Record(string answer, bool ignore)
    {
        if (offered is not var (key, names)) return;
        var files = string.Join(", ", names);
        log?.LogInformation("Play with extra files in the game folder ({Files}): the player {Answer}", files, answer);
        prefs!.ModsAnswer = $"{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm zzz", System.Globalization.CultureInfo.InvariantCulture)}: {answer}: {files}";
        if (ignore) prefs.ModsIgnored = key;
        savePrefs?.Invoke();
    }

    public IReadOnlyList<string>? IgnoredMods => prefs is null ? rest.IgnoredMods : prefs.ModsIgnored is { } k ? [.. k.Split('|').Select(f => f[..f.LastIndexOf(':')])] : null;
    public void AskModsAgain()
    {
        if (prefs is null) { rest.AskModsAgain(); return; }
        prefs.ModsIgnored = null;
        savePrefs?.Invoke();
    }

    // a folder that cannot be listed or a backup folder that cannot be made: nothing was moved
    static FileMove Guard(Func<FileMove> move)
    {
        try { return move(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(false, "Mods.Failed"); }
    }

    /// <summary>The files of the game folder a clean install does not have, for the exit dialog; null when there are none, the folder cannot be read or the game is not of the clean list's build (<see cref="GameFolderMods.Judges"/>).</summary>
    ModFiles? FindMods(GameInstall g)
    {
        if (!GameFolderMods.Judges(g.ClientExe, startBuild)) return null;
        try { return GameFolderMods.Find(Path.GetDirectoryName(g.ClientExe)!); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    const string AppControl = "windowsdefender://appbrowser";

    /// <summary>
    /// Runs the installers <see cref="Runtimes"/> picks one after the other, off the calling thread (a rejected rights prompt ends the rest). <c>Launch.NoRuntimes</c> when there are none.
    /// </summary>
    public Result RunGameRuntimes()
    {
        if (runInstaller is null) return rest.RunGameRuntimes();
        IReadOnlyList<(string File, string Args)> files;
        try { files = install() is { } g ? Runtimes(g.Folder) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return Result.Fail("Launch.NoRuntimes"); }
        if (files.Count == 0) return Result.Fail("Launch.NoRuntimes");
        // a second press while the installers run starts no second chain
        if (Interlocked.Exchange(ref installing, 1) == 1) return Result.Success;
        _ = Task.Run(async () =>
        {
            try
            {
                foreach (var (file, args) in files)
                    try { await runInstaller(file, args); }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log?.LogWarning("A game component was not installed: {Error}", e.Message); return; }
            }
            finally { Interlocked.Exchange(ref installing, 0); }
        });
        return Result.Success;
    }

    int installing;

    /// <summary>
    /// What Steam's first-time setup installs for the 32-bit game, from the first redist folder that has any (<c>_CommonRedist</c> or <c>redist</c> in the game folder, else Steam's shared <c>_CommonRedist</c> beside the
    /// game's library folder), in this order and only the ones present: Visual C++ 2010 and 2005 (<c>vcredist/&lt;year&gt;/vcredist_x86.exe</c>), then DirectX's <c>DirectX/*/DXSETUP.exe</c>. Never the x64, 2012 or 2022 ones
    /// (the game ships the 2015-2022 DLLs). <c>/passive</c> (progress, no questions) is the 2010 installer's documented switch, <c>/silent</c> DXSETUP's; the 2005 installer has no switch that keeps its progress.
    /// </summary>
    internal static IReadOnlyList<(string File, string Args)> Runtimes(string folder)
    {
        foreach (var root in new[] { "_CommonRedist", "redist", Path.Combine("..", "Steamworks Shared", "_CommonRedist") }.Select(r => Path.GetFullPath(Path.Combine(folder, r))).Where(Directory.Exists))
        {
            var found = new List<(string, string)>();
            foreach (var (year, args) in new[] { ("2010", "/passive /norestart"), ("2005", "") })
                if (Path.Combine(root, "vcredist", year, "vcredist_x86.exe") is var vc && File.Exists(vc)) found.Add((vc, args));
            if (Path.Combine(root, "DirectX") is var dx && Directory.Exists(dx))
                found.AddRange(Directory.EnumerateFiles(dx, "DXSETUP.exe", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase).Select(f => (f, "/silent")));
            if (found.Count > 0) return found;
        }
        return [];
    }

    static async Task RunInstaller(string path, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) });
        if (p is not null) await p.WaitForExitAsync();
    }
    public void ToggleDevTools() => rest.ToggleDevTools();
    /// <summary>The launcher has updated itself: apply the downloaded update and start the new one (never while the game runs).</summary>
    public void RestartLauncher() { if (restart?.Invoke() != true) rest.RestartLauncher(); }

    public Result StartGame(string url)
    {
        // first of all: a watch deciding now to start the game again with the kit sees this start, however long its checks take
        Interlocked.Increment(ref starts);
        if (install() is not { } g || !File.Exists(g.ClientExe)) return Result.Fail("Launch.NoGame");
        if (url.Any(c => char.IsWhiteSpace(c) || c == '"')) return Result.Fail("Launch.Failed");
        if (isRunning(g.ClientExe) && WaitForPrevious(g.ClientExe) is { } refused) return refused;
        // the game's own start code quits with exit code 0 (after a box) when Windows has under 512 MB available: start it only when it will run (#1247)
        if (availableMemory?.Invoke() is { } free && free < GameMemory.StartNeeds)
        {
            log?.LogWarning("The game is not started: Windows has {Free} MB of physical memory available, the game quits at once with less than {Needed} MB", free / (1024 * 1024), GameMemory.StartNeeds / (1024 * 1024));
            return Result.Fail("Launch.LowMemory");
        }
        // direct or the player kit (docs/launcher.md#direct-connection): the server's switch is read once, now, and the decision holds for this whole start
        var plan = direct is null || startDirect is null ? new DirectPlan(null, "this launcher has no direct connection") : direct.PlanAsync(g.ClientExe).GetAwaiter().GetResult();
        // version, files, exe and setup block a start with the dashboard's text (setup never for a direct start); display is probed too: when the game then closes right away, its warning is named (WhenGameExitsAsync); ponytail: the first start after a cold cache waits for the server's answer (5 s at most) on this thread
        var results = checks?.RunAsync(false, true, plan.Host is not null).GetAwaiter().GetResult();
        if (results?.FirstOrDefault(r => r.Level == "block" && r.Id is "version" or "files" or "exe" or "setup") is { } blocked) return Result.Fail(blocked.Text);
        displayWarning = results?.FirstOrDefault(r => r is { Id: "display", Level: "warn" });
        startBuild = results?.FirstOrDefault(r => r.Id == "version")?.Args?.GetValueOrDefault("build");
        var (host, why) = (plan.Host, plan.Why);
        string? patch = null, failed = null;
        var param = Random.Shared.Next();
        preflight = plan.Preflight;
        // this start has no mode yet: the last one's must not show while it waits for Steam or if it fails, nor the last one's note
        lastStartMode = null;
        startNote = null;
        closedByPlayer = false;
        StartStateChanged?.Invoke();
        var withSteam = SteamUp();
        CarryGraphics(withSteam);

        // one start of the game (the first, or the retry without Steam): a refused host patch falls back to the kit when it is set up, else the start fails with Launch.Unsupported
        Started? Go(bool steam)
        {
            var game = Launch(g, url, param, steam, host, why, patch, out var refused);
            if (refused is null) return game;
            // the host patch refused: that game was ended, never resumed
            patch = "refused: " + refused;
            SendReport("patch");
            if (!direct!.KitSetUp)
            {
                log?.LogWarning("The direct start was refused and the old connection setup is not in place, the start fails: {Why}", refused);
                history?.Add(new(DateTimeOffset.Now, TimeSpan.Zero, null, false, steam ? "steam" : "nosteam", null, "direct", patch, direct.CrashReporterOff, Preflight: preflight));
                failed = "Launch.Unsupported";
                return null;
            }
            direct.Fail();
            log?.LogWarning("The direct start was refused, starting with the old connection setup instead: {Why}", refused);
            // the setup check passed because the start was direct: the kit start needs it now (a port another program holds, a setup that is gone)
            if (checks?.RunAsync(false, true, false).GetAwaiter().GetResult().FirstOrDefault(r => r is { Id: "setup", Level: "block" }) is { } setup)
            {
                log?.LogWarning("The old connection setup is not ready, the start fails: {Problem}", setup.Text);
                failed = setup.Text;
                return null;
            }
            (host, why) = (null, "the direct start was refused");
            return Launch(g, url, param, steam, null, why, patch, out _);
        }

        var game = Go(withSteam);
        if (game is null) return Result.Fail(failed ?? StartFailure(GameProcess.StartError));
        // the client quit at once because Steam is not there: once more without Steam, and never again
        if (withSteam && QuitEarly(game.Game) == SteamMissing)
        {
            log?.LogInformation("The game quit with {Code} after {Seconds} s when started with Steam; starting it again without Steam", SteamMissing, (int)game.Ran.Elapsed.TotalSeconds);
            game.Game.Dispose();
            CarryGraphics(false);
            game = Go(false) is { } retry ? retry with { Retried = true } : null;
            if (game is null) return Result.Fail(failed ?? StartFailure(GameProcess.StartError));
            withSteam = false;
        }
        // the process of the last start is the one watched (a process the watch never took is let go)
        Interlocked.Exchange(ref started, game)?.Game.Dispose();
        if (borderless) _ = Task.Run(() => KeepBorderless(game.Game));
        // the mode is told only now, once the game has really started: a start that failed says nothing of Steam
        lastStartMode = withSteam ? "steam" : "nosteam";
        StartStateChanged?.Invoke();
        return Result.Success;
    }

    /// <summary>
    /// The client runs. With a window: shown, and the start is refused (<c>Launch.AlreadyRunning</c>). Without one it is a game still closing (Alt+F4, leaving a room, a slow exit) or a copy a crash left behind: waited for up to
    /// <c>leftOverWithin</c> (20 s, <see cref="ClosingGame"/> says so), the start goes on when it exits (null); one still there then is <c>Launch.LeftOver</c>. A window that shows meanwhile (a game started elsewhere) ends the wait as a window does.
    /// </summary>
    Result? WaitForPrevious(string exe)
    {
        var (limit, step, waited) = (leftOverWithin ?? TimeSpan.FromSeconds(20), poll ?? TimeSpan.FromSeconds(1), Stopwatch.StartNew());
        try
        {
            for (var first = true; ; first = false)
            {
                var seen = processes?.Invoke(exe) ?? [];
                var shown = seen.FirstOrDefault(p => p.Window != 0).Window;
                if (first) log?.LogInformation("The client runs before the start: {Processes}", Describe(seen));
                if (shown != 0)
                {
                    bringToFront?.Invoke(shown);
                    log?.LogInformation("The client has a window ({Window}) after {Seconds:0.0} s: the game is already running", shown, waited.Elapsed.TotalSeconds);
                    return Result.Fail("Launch.AlreadyRunning");
                }
                if (!isRunning(exe))
                {
                    log?.LogInformation("The client without a window exited after {Seconds:0.0} s: the start goes on", waited.Elapsed.TotalSeconds);
                    return null;
                }
                if (waited.Elapsed >= limit)
                {
                    // #1325: a game that crashed stays alive behind Windows' error-reporting window, which nobody sees after a hunt: it is ended here instead of refusing the start
                    if (endCrashed?.Invoke([.. seen.Select(p => p.Id)]) is { Count: > 0 } ended)
                    {
                        log?.LogWarning("The client without a window was held by Windows' error reporting after {Seconds:0.0} s, a crashed game: ending pid {Ended}", waited.Elapsed.TotalSeconds, string.Join(", ", ended));
                        if (!isRunning(exe)) return null;
                    }
                    log?.LogWarning("The client without a window still runs after {Seconds:0.0} s: a left-over copy, {Processes}", waited.Elapsed.TotalSeconds, Describe(seen));
                    return Result.Fail("Launch.LeftOver");
                }
                if (first) SetClosing("Launch.ClosingPrevious");
                Thread.Sleep(step);
            }
        }
        finally { SetClosing(null); }
    }

    /// <summary>"pid 41 (no window), pid 42 (window 777)"</summary>
    static string Describe(IReadOnlyList<ClientProcess> seen) => seen.Count == 0 ? "none seen" : string.Join(", ", seen.Select(p => $"pid {p.Id} ({(p.Window == 0 ? "no window" : "window " + p.Window)})"));

    public async Task<Result> CloseGameAsync()
    {
        if (install() is not { } g) return Result.Success;
        // the player ends the game: it is not started again with the kit
        closedByPlayer = true;
        log?.LogInformation("Close the game: asked, the client runs as {Processes}", Describe(processes?.Invoke(g.ClientExe) ?? []));
        var denied = false;
        if (stopClient is not null)
        {
            SetClosing("Launch.Closing");
            try { denied = await stopClient(g.ClientExe, TimeSpan.FromSeconds(10)); }
            finally { SetClosing(null); }
        }
        if (!isRunning(g.ClientExe))
        {
            log?.LogInformation("Close the game: the client is closed");
            return Result.Success;
        }
        log?.LogWarning("Close the game: the client still runs ({Why})", denied ? "access denied" : "not ended");
        return Result.Fail(denied ? "Launch.CloseDenied" : "Launch.CloseFailed");
    }

    /// <summary>A text key while a start waits for the previous game or "Close the game" works; null otherwise.</summary>
    public string? ClosingGame => closingGame;
    volatile string? closingGame;
    void SetClosing(string? text) { if (closingGame == text) return; closingGame = text; StartStateChanged?.Invoke(); }

    /// <summary>The graphics settings follow the start's mode (<see cref="GameFiles.CarryGraphics"/>), then the display mode's file is written (<c>display</c>); a failure is logged and never blocks the start.</summary>
    void CarryGraphics(bool withSteam)
    {
        if (settings is not null && appData is not null && GameFiles.CarryGraphics(settings, appData, withSteam) is { } error) log?.LogWarning("The graphics settings could not be copied for the start: {Error}", error);
        if (display?.Invoke(withSteam) is not var (keep, failed)) return;
        borderless = keep;
        if (failed is not null) log?.LogWarning("The graphics file could not be written for the borderless display mode: {Error}", failed);
    }

    /// <summary>The display mode of the coming start is Borderless (<c>display</c>).</summary>
    bool borderless;

    /// <summary>Keeps the started game's window borderless until the process has exited (<see cref="Borderless.KeepAsync"/>, every <c>poll</c>).</summary>
    async Task KeepBorderless(GameProcess game)
    {
        // the watch disposes the process once it has exited: it is then gone too
        bool Running() { try { return game.ExitCode() is null; } catch (InvalidOperationException) { return false; } }
        await Borderless.KeepAsync(Borderless.Win32, game.Id, Running, poll ?? TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// Completes when the process the last <see cref="StartGame"/> started (the retry after a 16010) has ended, and records the run (<see cref="LastRun"/>): its mode, exit code and whether a window showed. Without such a
    /// process (the game was started by something else) the client is looked up by its exe: awaited for up to a minute (null: it never appeared), then watched until it is gone. Early: it ended within <c>earlyWithin</c> (20 s)
    /// of its start, with a known exit code. A direct session that did not connect (<see cref="DirectMode.Ended"/>) is started again at once with the player kit when it is set up, once (<see cref="RetryWithKit"/>), and that
    /// game is watched instead, unless the game showed no window (<see cref="NoWindowWithin"/>: it is ended, cause <c>nowindow</c>, and nothing is started again). ponytail: polls every <c>poll</c> (1 s), so <see cref="GameExit.Seconds"/> may be a poll late.
    /// </summary>
    public async Task<GameExit?> WhenGameExitsAsync()
    {
        if (install() is not { } g) return null;
        var step = poll ?? TimeSpan.FromSeconds(1);
        var dir = Path.GetDirectoryName(g.ClientExe);
        var held = Interlocked.Exchange(ref started, null);
        var generation = Volatile.Read(ref starts);
        if (held is null)
        {
            for (var waited = Stopwatch.StartNew(); !isRunning(g.ClientExe) && waited.Elapsed < (appearWithin ?? TimeSpan.FromMinutes(1));) await Task.Delay(step);
            if (!isRunning(g.ClientExe)) return null;
        }
        while (true)
        {
            // the run: when it started (seen, without a held process), how long it ran, its exit code and whether it ever showed a window (without a held process it is looked up again while it is not found yet)
            var (at, ran, mode, retried) = held is null ? (DateTimeOffset.Now, Stopwatch.StartNew(), lastStartMode, false) : (held.At, held.Ran, held.Mode, held.Retried);
            var game = held?.Game;
            var (window, windowless, stopTried) = (false, false, false);
            var sinceMemory = Stopwatch.StartNew();
            try
            {
                do
                {
                    game ??= find?.Invoke(g.ClientExe);
                    if (!window && game?.WindowVisible() == true)
                    {
                        window = true;
                        log?.LogInformation("The game's first window showed {Seconds:0.0} s after its start", ran.Elapsed.TotalSeconds);
                    }
                    // a game of ours started without Steam that still has no window: ended here, or it stays behind as a left-over copy (the next start would find it and refuse). It was never judged as connected or not
                    if (!window && !stopTried && held is not null && mode == "nosteam" && stopClient is not null && ran.Elapsed >= (noWindowWithin ?? NoWindowWithin) && game?.ExitCode() is null)
                    {
                        stopTried = true;
                        log?.LogWarning("The game started without Steam has no window after {Seconds} s: ending it ({Processes})", (int)ran.Elapsed.TotalSeconds, Describe(processes?.Invoke(g.ClientExe) ?? []));
                        // Windows refused (access denied): the game still runs and is watched as before, once; it is not told to the player as ended
                        if (await stopClient(g.ClientExe, TimeSpan.FromSeconds(3)))
                        {
                            log?.LogWarning("The game without a window could not be ended: Windows refused (access denied)");
                            continue;
                        }
                        windowless = true;
                        log?.LogInformation("The game without a window was ended");
                        break;
                    }
                    if (game is not null && sinceMemory.Elapsed >= (memoryEvery ?? MemoryEvery))
                    {
                        sinceMemory.Restart();
                        LogMemory(game, false);
                    }
                    // the run ends when the process held has exited; without one, when the exe is gone or the process found has exited (a process that is still listed after its exit, or a second one started at once, must not keep the watch going)
                } while ((held is not null || isRunning(g.ClientExe)) && game?.ExitCode() is null && await Delay(step));
                // seen ended now: every process of that game (its browser's helpers have the same exe name and may outlive it by a moment) started before
                var ended = DateTime.UtcNow;
                if (game is not null) LogMemory(game, true);
                var (code, elapsed) = (game?.ExitCode(), ran.Elapsed);
                // a short run that quit normally (the log shows a hunt, then WM_CLOSE or the game's own exit) is not a failure
                var quit = code == 0 && window && elapsed < TimeSpan.FromSeconds(60) && dir is not null ? GameLog.QuitCleanly(dir, at) : null;
                // a direct session: did it connect (the game's connect result read from its memory, then its connect request in this start's netlog, then the exit code and the time)? One that did not marks the failure, whatever its
                // exit; one that lasted clears it. The read has stopped at the exit
                // no verdict for a game that never showed a window and was ended by the launcher, nor for the fallback start without Steam that quit without one: it never got as far as the connection, so the direct session is not marked failed and nothing is started again
                var skipVerdict = windowless || retried && !window;
                var read = held?.Connect is { } reading && !skipVerdict ? await reading : null;
                var verdict = held?.Connection == "direct" && !skipVerdict ? direct!.Ended(code, elapsed, dir is null ? null : GameLog.Connect(dir, at), read, held.Preflight) : null;
                // what decides between the usual causes, once, for a direct session that did not connect: never a proxy's name
                var setup = verdict?.Connected == false ? winHttp?.Invoke() : null;
                var run = LastRun = new GameRun(at, elapsed, code, window, mode, quit, held?.Connection, held?.Patch, held?.CrashReporterOff, verdict?.Text, verdict?.Evidence, held?.Preflight, read?.Status, read?.ErrorText, setup, held?.CrashRedirected);
                history?.Add(run);
                log?.LogInformation("Game exited: code {Code}, {Seconds} s, window seen {Window}", code?.ToString() ?? "unknown", (int)elapsed.TotalSeconds, window);
                if (verdict is not null) log?.LogInformation("The direct session connected: {Connected} ({Evidence})", verdict.Text, verdict.Evidence);
                if (setup is not null) log?.LogInformation("The PC's WinHTTP setup: {Setup}", setup);
                // not connected, with the kit set up, in a run under 5 minutes (a game left on its error page for an hour is not started again when the player closes it): the game starts again at once with the kit, and the operator hears of it
                // as of any failed start
                if (verdict?.Connected == false && direct!.KitSetUp && elapsed < (retryWithin ?? DirectMode.Lasting) && await RetryWithKit(g, held!, generation, ended) is { } kit)
                {
                    SendReport(run.Trigger ?? "short");
                    held = kit;
                    continue;
                }
                var early = !windowless && code is not null && elapsed < (earlyWithin ?? TimeSpan.FromSeconds(20));
                var cause = windowless ? "nowindow" : code is { } exit ? early ? Cause(exit, retried) : OwnCause(exit) : null;
                // #1253: an abort within a minute with files in the game folder that a clean install does not have (a mod's old copy of d3d9.dll aborts as the game creates its Direct3D device): they are named, whatever else is told
                var mods = !windowless && code == StackBufferOverrun && elapsed < (modsWithin ?? ModsWithin) ? FindMods(g) : null;
                if (mods is not null)
                {
                    cause = "mods";
                    log?.LogWarning("The game aborted after {Seconds} s with files in its folder that are not the game's: {Files}", (int)elapsed.TotalSeconds, string.Join(", ", mods.Extra.Concat(mods.Changed)));
                }
                // #1466: access denied within the early time is Windows' loader refusing the game a file before any of its code ran: the file is named for the problem report (none found: something refuses the game itself). Only a
                // log line: whatever goes wrong in it must not keep the dialog from showing
                if (early && code == AccessDenied)
                    try { log?.LogWarning("Windows refused the game access at its start: {File}", StartFiles.Refused(g.ClientExe) ?? "every start file opened; the refusal comes from elsewhere (a security program or policy?)"); }
                    catch (Exception e) { log?.LogWarning(e, "The files of the game's start could not be checked"); }
                // the game closed while it looked for the router (#1217): the netlog is the evidence, so it wins over the clock and the display warning. Only the exits of a frozen window the player or Windows ended: 0 (closed), 1 (Task Manager's End task),
                // -805306369 (Windows ending the window that does not respond); a real crash keeps its crash advice, and a game the watch ended (no window) never is a router close
                var router = !windowless && code is 0 or 1 or HungWindow && elapsed < (routerWithin ?? TimeSpan.FromSeconds(60)) && dir is not null && GameLog.InNetworkStartup(dir, at) == true;
                var ahead = early && code == 0 && !router ? clock?.Ahead : null;
                // a direct session that did not connect, early or not: with the kit set up (its start again failed) and the failure marked the next starts use it (a first 12007 marks nothing: the next start is direct, nothing is said); without the kit the player is told whether the server answers the launcher (then the old setup is offered) or not
                var directOutcome = verdict?.Connected != false ? null : direct!.KitSetUp ? direct.Holds ? "kit" : null : await direct.ReachAsync() ? "setup" : "offline";
                if (directOutcome is not null) log?.LogWarning("The direct start could not connect (exit {Code}, {Seconds} s): {Outcome}", code, (int)elapsed.TotalSeconds, directOutcome switch
                {
                    "kit" => "the next starts use the old connection setup",
                    "setup" => "the old connection setup is not in place, the server answers the launcher: the setup is offered",
                    _ => "the server does not answer the launcher either",
                });
                // the display warning is named where the generic text would show: not for a cause of its own (Steam, app control, a DLL) nor an off clock; the graphics codes keep it (a main adapter with no screen is what fails 16011)
                var warned = Interlocked.Exchange(ref displayWarning, null);
                // a direct session that lasted proves the direct connection on this PC: the old connection setup may go now (docs/launcher.md#removing-the-old-connection-setup)
                var legacy = held is not null && verdict?.Connected != false && legacyDue?.Invoke(held.Connection, elapsed) == true;
                return new GameExit(code ?? 0, (int)elapsed.TotalSeconds, mode ?? "", early, cause, ahead, early && cause is "closed" or "crash" or "graphics" && ahead is null && !router ? warned : null, mods is null ? directOutcome : null, router, mods, legacy);
            }
            finally { game?.Dispose(); }
        }
    }

    /// <summary>
    /// A direct session did not connect and the kit is set up: as after a refused host patch, the <c>setup</c> check runs again (it passed only because the start was direct), then the same start (server, number, Steam or not)
    /// with the kit, at once, and the note says so (<see cref="StartNote"/>). Null when the check blocks or the game does not start: the mark holds, the next start uses the kit (a first 12007 left no mark: the next start is direct). Never tried twice: the kit start is not judged.
    /// Nothing is started when another copy of the game runs (the player or Steam started it: a process of the exe started after the game was seen <paramref name="ended"/>), a newer start was made (<paramref name="generation"/>:
    /// the count of starts when this watch began) or the player closed the game from the launcher.
    /// </summary>
    async Task<Started?> RetryWithKit(GameInstall g, Started failed, int generation, DateTime ended)
    {
        if (checks is not null && (await checks.RunAsync(false, true, false)).FirstOrDefault(r => r is { Id: "setup", Level: "block" }) is { } setup)
        {
            log?.LogWarning("The direct start could not connect and the old connection setup is not ready: {Problem}", setup.Text);
            return null;
        }
        // the replacement is another process with its own patches: the join's flag is cleared first and set again only once it is known to have them, so a report that is lost leaves it false. The clear waits up to lodgeClearWithin,
        // so it comes before the guard below, which must be the last look before the start; when the guard stops the retry the flag stays false, which is right (the direct process has exited)
        await TellLodgePatchesAsync(failed.Url, false);
        // another copy: Windows still lists the game that has just ended while the launcher holds its handle, and its browser's helpers (the same exe name) may outlive it by a moment; all of them started before it
        // ended, so only a process started since is one (one whose start Windows does not tell is not)
        var why = closedByPlayer ? "the player closed it" : Volatile.Read(ref starts) != generation ? "a newer start was made"
            : (processes is null ? isRunning(g.ClientExe) : processes(g.ClientExe).Any(p => p.Started > ended)) ? "another copy of the game runs" : null;
        if (why is not null)
        {
            log?.LogInformation("The direct start could not connect; the game is not started again: {Why}", why);
            return null;
        }
        log?.LogWarning("The direct start could not connect, starting the game again with the old connection setup");
        var kit = Launch(g, failed.Url, failed.Param, failed.Mode == "steam", null, "the direct start could not connect", null, out _);
        if (lodges) await TellLodgePatchesAsync(failed.Url, true);
        if (kit is null) return null;
        if (borderless) _ = Task.Run(() => KeepBorderless(kit.Game));
        startNote = "Launch.DirectRetry";
        StartStateChanged?.Invoke();
        return kit;
    }

    /// <summary>
    /// How long a game started without Steam may show no window before the watch ends it. The window is there within seconds of the start (problem reports: the game's connect result, which comes after it, is read 2 to 7 s after
    /// the start, 28 s at the slowest), so a minute leaves a slow disk or PC room and still ends a game that will never show one (a graphics driver that hangs) well before the player starts it again.
    /// </summary>
    internal static readonly TimeSpan NoWindowWithin = TimeSpan.FromSeconds(60);

    /// <summary>The exit code of a game Windows ended because its window did not respond.</summary>
    const int HungWindow = -805306369;

    /// <summary>How often the watch logs the running game's memory.</summary>
    internal static readonly TimeSpan MemoryEvery = TimeSpan.FromSeconds(30);

    /// <summary>One line of the game's memory (<see cref="GameMemory.Line"/>); nothing when the process is gone for good or Windows does not tell. Never throws: the watch must outlive a process that has just ended.</summary>
    void LogMemory(GameProcess game, bool exited)
    {
        try { if (game.Memory?.Invoke() is { } m) log?.LogInformation("{Line}", m.Line(exited)); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or ObjectDisposedException) { }
    }

    /// <summary>The key of the text for a start that failed with this Windows error (0: none known): 740 (<c>ERROR_ELEVATION_REQUIRED</c>) is the exe's compatibility setting "Run this program as an administrator".</summary>
    internal static string StartFailure(int windowsError) => windowsError == ElevationRequired ? "Launch.StartElevation" : "Launch.StartFailed";

    internal const int ElevationRequired = 740;

    /// <summary>The cause of a game that closed right away: steam (16010 of the no-Steam retry after a start with Steam that quit with 16010 too: both were tried), blocked (app control), runtime (a DLL not found), dll (a function a game file imports is missing: a file replaced), closed (exit 0), crash (anything else); and the game's own codes of <see cref="OwnCause"/> at any run time.</summary>
    internal static string Cause(int code, bool retried) => code switch
    {
        SteamMissing when retried => "steam",
        Blocked => "blocked",
        DllNotFound => "runtime",
        EntryPointNotFound => "dll",
        0 => "closed",
        _ => OwnCause(code) ?? "crash",
    };

    /// <summary>The cause of one of the game's own start-up exit codes (docs/launcher.md, "The game's own exit codes"), judged whatever the run time; null for any other code (16003 and 16010 included).</summary>
    internal static string? OwnCause(int code) => code switch
    {
        16001 => "session",
        16002 => "connect",
        16004 => "launch",
        16007 => "running",
        16008 => "settings",
        16009 or 16011 => "graphics",
        _ => null,
    };

    static async Task<bool> Delay(TimeSpan step)
    {
        await Task.Delay(step);
        return true;
    }

    public Task<ProblemReport> BuildReportAsync(string trigger) => reports is null ? rest.BuildReportAsync(trigger) : reports.BuildAsync(trigger);
    public Task<ReportSent> SendReportAsync(ProblemReport report) => reports is null ? rest.SendReportAsync(report) : reports.SendAsync(report);
    public string SaveReport(ProblemReport report) => reports is null ? rest.SaveReport(report) : reports.Save(report);
    public string ReportConsent
    {
        get => reports?.Consent ?? rest.ReportConsent;
        set { if (reports is null) rest.ReportConsent = value; else reports.Consent = value; }
    }

    /// <summary>Builds and sends a problem report by itself, off the calling thread, when the player agreed to that (<c>report_consent</c> auto); the outcome is logged.</summary>
    void SendReport(string trigger)
    {
        if (reports is not { Consent: "auto" } r) return;
        _ = Task.Run(async () =>
        {
            var sent = await r.SendAsync(await r.BuildAsync(trigger));
            log?.LogInformation("Problem report ({Trigger}) sent by itself: {Result}", trigger, sent.Reference ?? sent.Error);
        });
    }

    // ponytail: one start at a time (the UI disables its button while one runs)
    readonly ManualResetEventSlim skipSteam = new();
    volatile bool waitingForSteam;
    string? lastStartMode, startNote;
    /// <summary>The count of starts (<see cref="StartGame"/>): a watch starts the game again only while it holds the last one.</summary>
    int starts;
    /// <summary>The player closed the game from the launcher since the last start.</summary>
    volatile bool closedByPlayer;
    /// <summary>The pre-flight of the last start (<see cref="DirectPlan.Preflight"/>), recorded with its runs.</summary>
    string? preflight;
    /// <summary>The process of the last start, kept for the watch; the watch takes it.</summary>
    Started? started;
    /// <summary>The <c>display</c> warning of the last start's install check, until the watch takes it.</summary>
    InstallCheck? displayWarning;
    /// <summary>The game's Steam build of the last start's install check (its <c>version</c> result); null when unknown: the folder's files are judged against the clean list (<see cref="CleanDlls.Judges"/>).</summary>
    string? startBuild;

    /// <param name="Retried">a start with Steam quit with 16010 and this process is the start without Steam that followed it</param>
    /// <param name="Connection">"direct" or "kit" (<see cref="GameRun.Connection"/>)</param>
    /// <param name="Patch">the host patch's result (<see cref="GameRun.HostPatch"/>)</param>
    /// <param name="CrashReporterOff">the game was started with <see cref="NoCrashReports"/> (<see cref="GameRun.CrashReporterOff"/>)</param>
    /// <param name="Preflight">the start's pre-flight (<see cref="GameRun.Preflight"/>)</param>
    /// <param name="CrashRedirected">the crash reporter was off on the command line: whether the patch retargeted its call at the launcher's routine (written and read back; <see cref="GameRun.CrashRedirected"/>); null when it was not off</param>
    /// <param name="Connect">a direct start: the read of the game's connect result (<see cref="GameConnect"/>), which ends at the latest when the game exits</param>
    sealed record Started(GameProcess Game, string Mode, DateTimeOffset At, Stopwatch Ran, bool Retried = false, string Connection = "kit", string? Patch = null, bool CrashReporterOff = false, string Url = "", int Param = 0,
        string? Preflight = null, Task<ConnectResult?>? Connect = null, bool? CrashRedirected = null);

    public bool WaitingForSteam => waitingForSteam;
    public string? LastStartMode => lastStartMode;
    public string? StartNote => startNote;
    public async Task<(string Mode, string Why)?> NextConnectionAsync()
    {
        if (install() is not { } g || direct is null) return null;
        // the server's announcement first (#1499): a fresh install has no saved name yet, and the start reads it as this does; off the UI thread, as PlanAsync is
        return await Task.Run(async () =>
        {
            await direct.ReachAsync();
            return Pair(direct.Describe(g.ClientExe));
        });
    }
    static (string, string) Pair(Connection c) => (c.Mode, c.Why);
    public event Action? StartStateChanged;
    public void StartWithoutSteam() { if (waitingForSteam) skipSteam.Set(); }

    /// <summary>The exit code of a client that quit with Steam missing.</summary>
    internal const int SteamMissing = 16010;
    // as the signed exit codes of Process: 3236495362 (blocked by Windows app control), 3221225781 (DLL not found) and 3221225785 (STATUS_ENTRYPOINT_NOT_FOUND)
    internal const int Blocked = unchecked((int)3236495362u), DllNotFound = unchecked((int)3221225781u), EntryPointNotFound = unchecked((int)3221225785u);
    /// <summary>STATUS_STACK_BUFFER_OVERRUN, also the C runtime's <c>abort</c> (a fast fail), as Process's signed exit code.</summary>
    internal const int StackBufferOverrun = unchecked((int)3221226505u);
    /// <summary>STATUS_ACCESS_DENIED as Process's signed exit code.</summary>
    internal const int AccessDenied = unchecked((int)3221225506u);
    /// <summary>How long after its start an abort is judged for files in the game folder (#1253): the affected players' aborts came 4 to 150 s after the start, median 11 s.</summary>
    internal static readonly TimeSpan ModsWithin = TimeSpan.FromSeconds(60);

    /// <summary>
    /// True: start with <c>/steam</c>. The box "Start the game using Steam" unchecked or Steam not installed: false at once. Signed in: true. Installed with nobody signed in: Steam is started minimized and waited for (<see cref="WaitingForSteam"/>) at most
    /// <c>steamWait</c> (20 s) or until <see cref="StartWithoutSteam"/>; false when it is late, so a Steam that updates itself does not hold the start, and the next start tries it again. Only the player's press
    /// of Start without Steam leaves Steam closed: the Steam this start launched, still without anybody signed in, is asked to exit (<see cref="SteamProbes.StopStarted"/>; never one that ran before). When the 20 s
    /// run out Steam is left alone, the player may be typing a sign-in code. Every way to false says why in the log.
    /// </summary>
    bool SteamUp()
    {
        if (startWithSteam?.Invoke() == false) return Without("the box \"Start the game using Steam\" is unchecked");
        if (!steam.Installed()) return Without("Steam is not installed");
        if (steam.SignedIn()) return true;
        if (!steam.Start()) return Without("nobody is signed in to Steam and Steam did not start");
        skipSteam.Reset();
        waitingForSteam = true;
        StartStateChanged?.Invoke();
        try
        {
            var (step, limit) = (poll ?? TimeSpan.FromSeconds(1), steamWait ?? TimeSpan.FromSeconds(20));
            for (var waited = Stopwatch.StartNew(); waited.Elapsed < limit;)
            {
                if (skipSteam.Wait(step))
                {
                    if (!steam.SignedIn()) steam.StopStarted?.Invoke();
                    return Without("the player pressed Start without Steam");
                }
                if (steam.SignedIn()) return true;
            }
            return Without($"nobody signed in to Steam within {limit.TotalSeconds:0} s");
        }
        finally
        {
            waitingForSteam = false;
            StartStateChanged?.Invoke();
        }
    }

    bool Without(string why)
    {
        log?.LogInformation("The game starts without Steam: {Why}", why);
        return false;
    }

    /// <summary>
    /// Starts the client in the exe's own folder (it finds its data and writes its logs relative to the working folder); null when it does not start. With <paramref name="host"/> the start is direct (<c>startDirect</c>):
    /// <paramref name="refused"/> is then why the host patch refused (that game was ended). One line in the log per start: the mode, the connection and why, the host patch's result.
    /// </summary>
    /// <param name="patch">The host patch's result of an earlier try of this start (a refused direct start before this kit one).</param>
    Started? Launch(GameInstall g, string url, int param, bool withSteam, string? host, string why, string? patch, out string? refused)
    {
        // a direct start without the hosts block: the crash reporter would send to its original service, with the player's id
        var off = host is not null && direct!.CrashReporterOff;
        var info = new ProcessStartInfo(g.ClientExe, Arguments(url, param, withSteam, off)) { WorkingDirectory = Path.GetDirectoryName(g.ClientExe) };
        // with the app id set the client does not ask Steam to start it again (that would run Steam's launch option), in either mode
        if (steamAppId is not null) info.Environment["SteamAppId"] = info.Environment["SteamGameId"] = steamAppId;
        var mode = withSteam ? "steam" : "nosteam";
        var connection = host is null ? "kit" : "direct";
        GameProcess? game;
        refused = null;
        GameProcess.StartError = 0;
        GameProcess.LodgePatches = false;  // a start that is not patched must not inherit the last one's answer
        var redirected = false;
        if (host is null) game = start(info);
        else
        {
            (game, refused, var call) = startDirect!(info, host);
            redirected = call == true && game is not null;
            // a game that did not start or could not be resumed was ended: whatever was written, nothing of it runs
            patch = refused is not null ? "refused: " + refused : game is null ? "none: the game did not start" : "applied";
        }
        // off: -nosentry in the arguments; redirected: the call that starts the reporter was retargeted at the launcher's routine as well
        var reporter = !off ? "on" : redirected ? "redirected" : "off";
        if (game is null) log?.LogWarning("The game did not start, mode {Mode}, connection {Connection} ({Why}), host patch {Patch}, crash reporter {Reporter}", mode, connection, why, patch ?? "none", reporter);
        else log?.LogInformation("Game process started, mode {Mode}, connection {Connection} ({Why}), host patch {Patch}, crash reporter {Reporter}", mode, connection, why, patch ?? "none", reporter);
        lodges = game is not null && GameProcess.LodgePatches;
        return game is null ? null : new(game, mode, DateTimeOffset.Now, Stopwatch.StartNew(), Connection: connection, Patch: patch, CrashReporterOff: off, Url: url, Param: param, Preflight: preflight,
            Connect: host is null ? null : ReadConnect(game), CrashRedirected: off ? redirected : null);
    }

    /// <summary>Reads a direct start's game for its connect result from its start (<see cref="GameConnect.WatchAsync"/>) and logs it at once; off the start's thread. Ends when the game's object is disposed. Never throws.</summary>
    Task<ConnectResult?> ReadConnect(GameProcess game)
    {
        // the known exe only: any other has no reader, and nothing is read
        if (game.Read is null) return Task.FromResult<ConnectResult?>(null);
        var since = Stopwatch.StartNew();
        return Task.Run(async () =>
        {
            // a disposed game (the Steam retry's first process, a start the watch never took) ends the wait at once, and the next look sees it gone
            var read = await GameConnect.Known.WatchAsync(game, () => since.Elapsed, every => Task.Delay(connectEvery ?? every, game.Disposed).ContinueWith(_ => { }, TaskScheduler.Default));
            if (read is not null) log?.LogInformation("The game's connect: {Result}", read.Text);
            else log?.LogInformation("The game's connect result was not read (not there before the game exited or within {Seconds} s)", (int)GameConnect.Within.TotalSeconds);
            return read;
        });
    }

    /// <summary>Watches a client started with Steam for <c>quitWithin</c> (5 s) or until its window shows: its exit code when it quit, else null.</summary>
    int? QuitEarly(GameProcess game)
    {
        var step = poll ?? TimeSpan.FromSeconds(1);
        for (var waited = Stopwatch.StartNew(); waited.Elapsed < (quitWithin ?? TimeSpan.FromSeconds(5));)
        {
            if (game.ExitCode() is { } code) return code;
            if (game.WindowVisible()) return null;
            Thread.Sleep(step);
        }
        return game.ExitCode();
    }
}
