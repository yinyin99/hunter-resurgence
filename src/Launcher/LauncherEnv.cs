using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using Microsoft.Extensions.Logging;
using Resurgence.Services;
using Microsoft.Win32;

namespace Resurgence.Launcher;

/// <summary>What this PC says: settings.json, the player's saved choices, the detected game and the Steam user. One instance for the whole app.</summary>
public sealed class LauncherEnv
{
    public Settings Settings { get; init; } = Settings.Load();
    public string PrefsPath { get; }
    public Prefs Prefs { get; }
    public GameSearch Search { get; private set; } = new(null, null, []);
    public GameInstall? Install => Search.Install;
    public string? SteamPath { get; private set; }
    /// <summary>SteamID64 of the Steam user signed in on this PC, null when Steam is not running or nobody is signed in.</summary>
    public string? SteamId64 { get; private set; }
    public bool SaveFailed { get; private set; }
    /// <summary>The launcher's version (x.y.z, without the build metadata).</summary>
    public static string AppVersion { get; } =
        (typeof(LauncherEnv).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];
    public string Version => AppVersion;

    /// <summary>Where a failed save of launcher.json or of Steam's option file is logged.</summary>
    internal ILogger Log { get; }
    readonly LauncherLog launcherLog;

    public LauncherEnv(string? prefsPath = null, LauncherLog? log = null)
    {
        launcherLog = log ?? LauncherLog.Default;
        Log = launcherLog.CreateLogger(typeof(LauncherEnv).FullName!);
        PrefsPath = prefsPath ?? Prefs.DefaultPath;
        Prefs = Prefs.Load(PrefsPath);
        Detect();
    }

    public void Detect()
    {
        SteamPath = Steam.InstallPath();
        var account = Steam.ActiveAccount();
        SteamId64 = account == 0 ? null : Steam.SteamId64(account);
        Search = GameFinder.Search(Settings, Prefs.GameFolder, Environment.GetCommandLineArgs().Skip(1), SteamPath);
    }

    /// <summary>The PC's clock against the server's, measured by the install check's request (<see cref="Checks"/>).</summary>
    public ServerClock Clock { get; } = new();

    LauncherKit? kit;
    /// <summary>The player kit of this launcher, one instance: its forwarder runs in this process and the install check asks whether a port keeps it down.</summary>
    public LauncherKit Kit => kit ??= new(Settings.ServerUrl, launcherLog.CreateLogger(typeof(LauncherKit).FullName!), DirectNextAsync);

    InstallChecks? checks;
    /// <summary>The install check of this PC (one instance: it remembers the server's build for a few minutes).</summary>
    public InstallChecks Checks => checks ??= InstallChecks.For(this);

    DirectMode? direct;
    HttpClient? switchClient;
    /// <summary>The direct connection of this PC (docs/launcher.md#direct-connection); the fallback is the player kit when it is set up. Each start reads the server's switch anew, waiting 3 s at most, and asks the announced name itself at the same time (the pre-flight, 3 s, then 5 s once more after a time-out).</summary>
    public DirectMode Direct => direct ??= new(Prefs, Save, Version, Settings.GameWebHost, () => Settings.ServerUrl?.Scheme == Uri.UriSchemeHttps && LauncherKit.SetupKey(DateTimeOffset.UtcNow) is null,
        hostsBlock: () => LauncherKit.HostsInPlace(), log: launcherLog.CreateLogger(typeof(DirectMode).FullName!),
        read: Settings.ServerUrl is { } server ? () => InstallChecks.ReadSwitchAsync(switchClient ??= LauncherServices.ServerClient(server, TimeSpan.FromSeconds(3)), Clock, Direct) : null, probe: DirectMode.ProbeAsync);

    /// <summary>The next start of the game in use is direct (<see cref="DirectMode.PlanAsync"/>: the server's switch is read now; no pre-flight, it only moves a start of a PC with the kit set up, which is never offered the setup).</summary>
    public async Task<bool> DirectNextAsync() => Install is { } g && (await Direct.PlanAsync(g.ClientExe, false)).Host is not null;

    LegacyCleanup? legacy;
    /// <summary>The old connection setup still on this PC and its removal (docs/launcher.md#removing-the-old-connection-setup).</summary>
    public LegacyCleanup Legacy => legacy ??= new(Prefs, Save, LegacyCleanup.Place.Default);

    public GameInstallInfo GameInstallInfo => new(Install?.Folder, Search.Source, Search.Others, Search.Gone);

    /// <summary>The picked folder (the install root or the exe's folder) is saved as the manual folder and the game is found again; cancelled (null) changes nothing.</summary>
    public Result ChooseGameFolder(Func<string?> pick)
    {
        if (pick() is not { } picked) return Result.Success;
        if (GameFinder.FromDir(Settings, picked) is not { } g) return Result.Fail("Settings.FolderNoGame");
        Prefs.GameFolder = g.Folder;
        Save();
        Detect();
        return Result.Success;
    }

    /// <summary>Forgets the manual folder; detection goes back to Steam.</summary>
    public void UseAutomaticGameFolder()
    {
        Prefs.GameFolder = null;
        Save();
        Detect();
    }

    /// <summary>Folder of the client exe: the game's logs live next to it.</summary>
    public string? ClientFolder => Install is null ? null : Path.GetDirectoryName(Install.ClientExe);

    public void Save()
    {
        try { Prefs.Save(PrefsPath); SaveFailed = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SaveFailed = true; FileSwap.Failed(Log, PrefsPath, e); }
    }

    /// <summary>The folder the player picked, or null when cancelled; whether it holds the game is up to the caller.</summary>
    public string? PickFolder()
    {
        return Application.Current.Dispatcher.Invoke(() =>
        {
            var d = new OpenFolderDialog { InitialDirectory = Install?.Folder ?? "" };
            return d.ShowDialog(Application.Current.MainWindow) == true ? d.FolderName : null;
        });
    }

    public static string? PickZip()
    {
        var d = new OpenFileDialog { Filter = "Zip|*.zip", CheckFileExists = true };
        return d.ShowDialog(Application.Current.MainWindow) == true ? d.FileName : null;
    }

    /// <summary>Open a folder in Explorer.</summary>
    public static void OpenFolder(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    /// <summary>Open Explorer with a file selected; a file name cannot hold a quote, so the quoted path is safe.</summary>
    public static void ShowFile(string path) => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));
}
