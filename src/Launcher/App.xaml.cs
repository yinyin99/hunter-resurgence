using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Resurgence.Launcher;

public partial class App : System.Windows.Application
{
    public App()
    {
        // dates and numbers follow the UI language too. Only the process defaults are set, so that a language chosen later
        // (LauncherLanguageSwitcher) shows after the reload: assigning CurrentCulture/CurrentUICulture here would pin this thread
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture =
            CultureInfo.GetCultureInfo(Pick(Prefs.Load(Prefs.DefaultPath).Language, CultureInfo.CurrentUICulture.Name));
        // the window ends the launcher itself (MainWindow.Closed), after its page and the forwarder have been cleaned up while the message loop still runs
        ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
    }

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);
        // the elevated copy that the old connection setup's removal starts (--hosts off): it removes the hosts block and exits, without a window
        if (LegacyCleanup.IsHostsOff(e.Args)) { Shutdown(LegacyCleanup.RemoveHostsBlock()); return; }
        started = true;
        LauncherLog.Default.WatchUi(Dispatcher);
        // no WebView2 Runtime: a plain message instead of a window that stays black
        string? webView2 = null;
        var missing = WebViewStart.RuntimeMissing(() => webView2 = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString());
        LauncherLog.Default.Write(LogLevel.Information, $"Launcher {LauncherEnv.AppVersion} started, WebView2 {(missing ? "Runtime missing" : webView2)}");
        if (missing)
        {
            WebViewStart.Report(WebViewStart.Problem.RuntimeMissing, false, null, null);
            Shutdown(1);
            return;
        }
        (MainWindow = new MainWindow()).Show();
        // the window of an update's restart is not the foreground one (the old process held it): ask for it, else blink in the taskbar
        if (Program.Restarted && LauncherUpdater.ShouldActivate(true, GameFiles.ClientRunning(Settings.Load().ClientExe)) && !MainWindow.Activate())
            Program.Flash(new System.Windows.Interop.WindowInteropHelper(MainWindow).Handle);
    }

    bool started;

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        if (started) LauncherLog.Default.Write(LogLevel.Information, $"Launcher closed, exit code {e.ApplicationExitCode}");
        base.OnExit(e);
    }

    /// <summary>The saved choice when it is one of the languages, else the closest to the Windows display language (de-AT: German), else English.</summary>
    public static string Pick(string? saved, string windows) =>
        (Resurgence.Ui.Languages.Find(saved) ?? Resurgence.Ui.Languages.Match(windows))?.Code ?? "en";
}
