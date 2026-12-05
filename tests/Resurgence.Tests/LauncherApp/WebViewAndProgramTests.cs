using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The web view's browser process look-up, and the second launcher taking over from the first.</summary>
public sealed class WebViewAndProgramTests
{
    [Fact]
    public void AWebViewBrowserProcessOfTheLauncherIsFoundAndOnceItIsGoneNoneIsLeft()
    {
        using var browser = new ProbeProcess("msedgewebview2"); // a browser process the launcher started is its direct child
        Assert.True(WebViewStart.BrowserChildrenGone(Environment.ProcessId));
        using var started = browser.Start();

        Assert.False(WebViewStart.BrowserChildrenGone(Environment.ProcessId));
        Assert.True(WebViewStart.BrowserChildrenGone(int.MaxValue)); // not this launcher's

        started.Kill(true);
        started.WaitForExit(5000);
        Assert.True(WebViewStart.BrowserChildrenGone(Environment.ProcessId));
    }

    [Fact]
    public void AReplacingLauncherTakesTheInstanceOverFromOneThatEndedWithoutReleasingItAndFromOneThatIsGone()
    {
        var name = "hunter-resurgence-test-" + Guid.NewGuid().ToString("N");
        // the old launcher: owns the mutex and ends without releasing it (its thread ends, Windows abandons the mutex)
        Mutex? abandoned = null;
        var old = new Thread(() => abandoned = new Mutex(true, name));
        old.Start();
        old.Join();

        using var ours = Mutex.OpenExisting(name);
        Assert.True(Resurgence.Launcher.Program.TakeOver(ours, 1234, TimeSpan.FromSeconds(10))); // abandoned: ours now
        ours.ReleaseMutex();
        Assert.True(Resurgence.Launcher.Program.TakeOver(ours, 1234, TimeSpan.FromSeconds(10))); // free: ours at once
        ours.ReleaseMutex();
        GC.KeepAlive(abandoned);
    }
}
