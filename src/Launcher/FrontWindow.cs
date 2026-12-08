using System.Runtime.InteropServices;

namespace Resurgence.Launcher;

/// <summary>
/// Windows asks "Do you want to DELETE the following certificate from the Root Store?" from the thread that removes the certificate, as a window with no owner: it opens behind the launcher's maximized window and is never
/// focused, and its default answer is No (#654's real-game test). While <see cref="Watch"/> runs, every visible window of that thread is put in front: topmost (works whichever process is in the foreground), without taking the focus (a key meant for the dialog that opens at the same moment must not answer the question, whose default is No).
/// </summary>
public static class FrontWindow
{
    /// <summary>How often the windows of the thread are looked at.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMilliseconds(200);

    /// <summary>Brings the windows that <paramref name="thread"/> (a native thread id, <see cref="CurrentThread"/>) opens to the front until the result is disposed.</summary>
    public static IDisposable Watch(uint thread)
    {
        var cts = new CancellationTokenSource();
        var done = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(Every);
            try
            {
                do ToFront(thread);
                while (await timer.WaitForNextTickAsync(cts.Token));
            }
            catch (OperationCanceledException) { }
        });
        return new Stop(cts, done);
    }

    sealed class Stop(CancellationTokenSource cts, Task done) : IDisposable
    {
        public void Dispose()
        {
            cts.Cancel();
            done.Wait();
            cts.Dispose();
        }
    }

    public static uint CurrentThread => GetCurrentThreadId();

    /// <summary>Whether <paramref name="window"/> is topmost (it is in front of every window that is not).</summary>
    public static bool IsTopmost(nint window) => (GetWindowLongPtr(window, ExStyle) & TopmostStyle) != 0;

    /// <summary>The visible top-level windows of <paramref name="thread"/>.</summary>
    public static List<nint> Windows(uint thread)
    {
        var found = new List<nint>();
        EnumWindows((w, state) =>
        {
            if (GetWindowThreadProcessId(w, out _) == thread && IsWindowVisible(w)) found.Add(w);
            return true;
        }, 0);
        return found;
    }

    static void ToFront(uint thread)
    {
        foreach (var w in Windows(thread).Where(w => !IsTopmost(w)))
        {
            SetWindowPos(w, Topmost, 0, 0, 0, 0, NoMove | NoSize | NoActivate | AsyncWindowPos);
        }
    }

    const int ExStyle = -20;
    const long TopmostStyle = 0x8;
    const uint NoSize = 1, NoMove = 2, NoActivate = 16, AsyncWindowPos = 16384;
    static readonly nint Topmost = -1;

    delegate bool EnumWindowsProc(nint window, nint param);

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, nint param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern long GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
