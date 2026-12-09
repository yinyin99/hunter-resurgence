using Resurgence.Launcher;
using System.Runtime.InteropServices;

namespace Resurgence.Tests.LauncherApp;

/// <summary>#654: Windows' "delete the certificate from the Root Store" question is a window of the removing thread with no owner; it must come to the front instead of opening behind the launcher.</summary>
public sealed class FrontWindowTests
{
    const uint WmClose = 0x10;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")] static extern int MessageBox(nint owner, string text, string caption, uint type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")] static extern nint FindWindow(string? cls, string caption);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] static extern bool PostMessage(nint window, uint message, nint w, nint l);

    /// <summary>The test puts a real topmost window on the desktop of whoever runs it: only the CI runner (GITHUB_ACTIONS is set there) has a desktop to spare.</summary>
    public static bool OnCi => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

    [Fact(SkipUnless = nameof(OnCi), Skip = "puts a window on the desktop; runs on the CI runner only")]
    public async Task AnOwnerlessQuestionOfTheThreadIsBroughtToTheFront()
    {
        var caption = "front-window-test-" + Guid.NewGuid().ToString("N");
        var started = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously); // else the rest of the test can run on the asking thread, inside SetResult, before it shows its window
        var asking = Task.Factory.StartNew(() =>
        {
            started.SetResult(FrontWindow.CurrentThread);
            using var front = FrontWindow.Watch(FrontWindow.CurrentThread);
            MessageBox(0, "FrontWindow test window, closes itself", caption, 0); // blocks until it is closed, as the store's question does
        }, TaskCreationOptions.LongRunning);
        await started.Task;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => FindWindow(null, caption) is var w && w != 0 && FrontWindow.IsTopmost(w), TimeSpan.FromSeconds(10)));
        }
        finally
        {
            // closed whatever the test found, and never waited for longer than 10 s
            SpinWait.SpinUntil(() => { PostMessage(FindWindow(null, caption), WmClose, 0, 0); return asking.IsCompleted; }, TimeSpan.FromSeconds(10));
            Assert.True(asking.IsCompleted);
        }
    }
}
