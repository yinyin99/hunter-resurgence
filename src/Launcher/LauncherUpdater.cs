using Resurgence.Services;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Resurgence.Launcher;

/// <summary>
/// The launcher's own update, shown on the existing patch screens: check at start, download (Downloading, Kind Launcher), then the "launcher updated" notice;
/// its OK button restarts into the new version (<see cref="ApplyAndRestart"/>). Nothing happens while the game runs, and any failure leaves the installed version.
/// </summary>
/// <param name="gameRunning">Whether the game runs, asked fresh before a check and before an apply.</param>
/// <param name="statusRunning">The same for the half-second status poll of the patch screens; null: <paramref name="gameRunning"/>. It may be a cached answer: only what is shown follows it, never what is done.</param>
public sealed class LauncherUpdater(UpdateManager manager, Func<bool> gameRunning, Func<bool>? statusRunning = null) : IPatchService
{
    const string Repo = "https://github.com/yinyin99/hunter-resurgence";

    volatile PatchStatus status = PatchStatus.Idle;
    UpdateInfo? downloaded;

    /// <summary>The updater of an installed launcher, with the releases of this repository as its feed; null when the launcher was not installed by Velopack (a dev run, the tests).</summary>
    public static LauncherUpdater? Create() =>
        VelopackLocator.IsCurrentSet && new UpdateManager(new GithubSource(Repo, null, false)) is { IsInstalled: true } m
            ? new(m, GameFiles.ClientBlocksNow, Every(TimeSpan.FromSeconds(10), GameFiles.ClientBlocksNow)) : null;

    /// <summary>The probe's last answer for <paramref name="span"/>: the patch screens ask every half second, and the probe (<see cref="GameFiles.ClientBlocks"/>) queries WMI while a game runs.</summary>
    internal static Func<bool> Every(TimeSpan span, Func<bool> probe)
    {
        var (at, last) = (DateTime.MinValue, false);
        return () =>
        {
            lock (probe)
            {
                if (DateTime.UtcNow - at >= span) (at, last) = (DateTime.UtcNow, probe());
                return last;
            }
        };
    }

    /// <summary>The new window comes to the front only after the restart of an update, and never over a running game.</summary>
    public static bool ShouldActivate(bool restartedAfterUpdate, bool gameRunning) => restartedAfterUpdate && !gameRunning;

    /// <summary>The update is found, downloaded and waiting for the restart.</summary>
    public bool Pending => downloaded is not null;

    public Task<PatchStatus> StatusAsync() => Pending ? Task.Run(() => (statusRunning ?? gameRunning)() ? PatchStatus.Idle : status) : Task.FromResult(status); // off the page's thread: the probe queries WMI while a game runs

    /// <summary>Check and download once. False when there was no update, the game runs, or something failed (the installed version stays).</summary>
    public async Task<bool> CheckAsync()
    {
        try
        {
            if (!manager.IsInstalled || await Task.Run(gameRunning)) return false; // off the caller's thread: the start calls this synchronously
            if (await manager.CheckForUpdatesAsync() is not { } update) return false;
            var asset = update.TargetFullRelease;
            status = new(PatchState.Downloading, DownloadKind.Launcher, 0, asset.Version.ToString(), asset.Size);
            await manager.DownloadUpdatesAsync(update, p => status = status with { Progress = p / 100.0 });
            downloaded = update;
            status = new(PatchState.Ready, Notice: LauncherNotice.LauncherReady);
            return true;
        }
        // a feed or download that fails in any way (network, checksum, a locked package folder) must not stop the launcher
        catch (Exception)
        {
            status = PatchStatus.Idle;
            return false;
        }
    }

    /// <summary>Applies the downloaded update and starts the new launcher; false (nothing done) when none is waiting or the game runs.</summary>
    public bool ApplyAndRestart()
    {
        if (downloaded is null || gameRunning()) return false;
        // the updater waits for this process to end; it ends through the window's clean close and Program's TerminateProcess (#1256), not through Velopack's Environment.Exit, which would run the DLL clean-up that crashes on Windows 10.
        // The log says that this stop is planned, not a crash
        LauncherLog.Default.Write(Microsoft.Extensions.Logging.LogLevel.Information, $"The launcher restarts to install version {downloaded.TargetFullRelease.Version}");
        manager.WaitExitThenApplyUpdates(downloaded.TargetFullRelease, false, true, WebViewStart.ForwardedArgs(Environment.GetCommandLineArgs().Skip(1))); // the restart keeps the arguments (Steam's %command%), but not the stale --wait-for of an earlier restart
        MainWindow.CloseForUpdate();
        return true;
    }
}
