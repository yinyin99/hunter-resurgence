using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The web view's start-up times and its process look-up, and the second launcher taking over from the first.</summary>
public sealed class WebViewAndProgramTests
{
    [Fact]
    public void TheOldLauncherIsGivenMoreTimeThanItsBrowserNeedsToEndAndTheRetryWaitsLessThanTheLoadTimeout()
    {
        Assert.True(WebViewStart.OldLauncherTimeout > WebViewStart.BrowserExitTimeout);
        Assert.True(WebViewStart.BusyDelay < WebViewStart.LoadTimeout);
        Assert.Equal(TimeSpan.FromSeconds(20), WebViewStart.LoadTimeout);
    }

    [Fact]
    public void AProcessWithoutBrowserChildrenHasNoneLeftAndAnIdNoProcessHasHasNone()
    {
        Assert.True(WebViewStart.BrowserChildrenGone(Environment.ProcessId));
        Assert.True(WebViewStart.BrowserChildrenGone(int.MaxValue));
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
