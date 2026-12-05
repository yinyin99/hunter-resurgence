using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>#1256: the window closes after its clean-up, also when the clean-up is done at once (no page, no forwarder: the restart without hardware acceleration) or hangs.</summary>
public class CleanCloseTests
{
    /// <summary>Closes a window with a <see cref="CleanClose"/> on a UI thread of its own and returns what happened: how often the clean-up ran, whether the window closed, the exception the dispatcher saw.</summary>
    static (int Runs, bool Closed, Exception? Error) Run(Func<Task> cleanUp, TimeSpan timeout, int closes = 1)
    {
        var (runs, closed, error) = (0, false, (Exception?)null);
        var thread = new Thread(() =>
        {
            var w = new Window { ShowActivated = false, Left = -10000, Top = -10000, Width = 50, Height = 50 };
            var clean = new CleanClose(w, () => { runs++; return cleanUp(); }, timeout, NullLogger.Instance);
            w.Closing += (_, e) => clean.OnClosing(e);
            w.Closed += (_, _) => { closed = true; w.Dispatcher.InvokeShutdown(); };
            w.Dispatcher.UnhandledException += (_, e) => { error = e.Exception; e.Handled = true; w.Dispatcher.InvokeShutdown(); };
            w.Show();
            // the title bar's X: WM_CLOSE
            var handle = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            for (var i = 0; i < closes; i++) PostMessage(handle, 0x0010, 0, 0);
            // a close that never comes is a failed test, not a hang
            var guard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            guard.Tick += (_, _) => w.Dispatcher.InvokeShutdown();
            guard.Start();
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        return (runs, closed, error);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    [Fact]
    public void ACleanUpThatIsDoneAtOnceStillClosesTheWindow()
    {
        var (runs, closed, error) = Run(() => Task.CompletedTask, TimeSpan.FromSeconds(5));
        Assert.Null(error);
        Assert.True(closed);
        Assert.Equal(1, runs);
    }

    [Fact]
    public void ACleanUpThatFailsStillClosesTheWindow()
    {
        var (_, closed, error) = Run(() => throw new InvalidOperationException("no page"), TimeSpan.FromSeconds(5));
        Assert.Null(error);
        Assert.True(closed);
    }

    [Fact]
    public void ACleanUpThatHangsIsGivenUpAfterTheTimeout()
    {
        var (_, closed, error) = Run(() => new TaskCompletionSource().Task, TimeSpan.FromMilliseconds(200));
        Assert.Null(error);
        Assert.True(closed);
    }

    [Fact]
    public void ASecondCloseWhileCleaningUpRunsTheCleanUpOnce()
    {
        var (runs, closed, _) = Run(async () => await Task.Delay(300), TimeSpan.FromSeconds(5), closes: 3);
        Assert.True(closed);
        Assert.Equal(1, runs);
    }
}
