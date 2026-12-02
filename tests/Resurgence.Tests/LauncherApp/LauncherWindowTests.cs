using System.Windows;
using Resurgence.Launcher;
using Resurgence.Services.Mocks;
using Microsoft.Extensions.Logging.Abstractions;

namespace Resurgence.Tests.LauncherApp;

/// <summary>#1271: the launcher window while the game runs, at the bridge's seams (<c>minimizeLauncher</c>, <c>launcherWindow</c>).</summary>
public class LauncherWindowTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory().FullName;
    readonly string exe;
    readonly List<bool> moves = [];
    volatile bool running, exits;
    bool startFails;

    public LauncherWindowTests()
    {
        exe = Path.Combine(dir, "client.exe");
        File.WriteAllText(exe, "");
    }

    public void Dispose() => Directory.Delete(dir, true);

    /// <summary>A bridge whose game has a window at once and exits when <c>exits</c> is set; the window moves are recorded (true: minimized, false: brought back).</summary>
    LauncherBridge Bridge(bool setting = true) => new(() => new(dir, exe), new MockLauncherBridge(NullLogger<MockLauncherBridge>.Instance), _ => running,
        _ => startFails ? null : Process(), LauncherFakes.Signed, null, poll: TimeSpan.FromMilliseconds(1), leftOverWithin: TimeSpan.FromMilliseconds(20), appearWithin: TimeSpan.FromMilliseconds(20),
        minimizeLauncher: () => setting, launcherWindow: m => { lock (moves) moves.Add(m); });

    GameProcess Process()
    {
        running = true;
        exits = false;
        return new(() => true, () => { if (exits) running = false; return exits ? 0 : null; });
    }

    [Fact]
    public async Task AStartThatRunsMinimizesOnceAndTheGameClosingBringsTheWindowBackBeforeTheWatchEnds()
    {
        var b = Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal([true], moves);
        var watch = b.WhenGameExitsAsync();
        await Task.Delay(30); // the hunt: nothing moves the window again (a player who restored it by hand keeps it)
        Assert.Equal([true], moves);
        exits = true;
        Assert.NotNull(await watch.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal([true, false], moves);
    }

    [Fact]
    public async Task AGameThatClosesRightAwayShowsItsDialogInAVisibleWindow()
    {
        var b = Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        exits = true;
        var exit = await b.WhenGameExitsAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(exit?.Early);
        Assert.Equal([true, false], moves); // the window was brought back before the exit dialog could open
    }

    [Fact]
    public void AStartThatFailsNeverMinimizes()
    {
        startFails = true;
        var b = Bridge();
        Assert.False(b.StartGame("srv://x").Ok);
        Assert.Equal("Launch.Failed", b.StartGame("srv://x y").Error);
        Assert.Empty(moves);
    }

    [Fact]
    public async Task WithTheBoxUncheckedTheWindowIsNeverMoved()
    {
        var b = Bridge(false);
        Assert.True(b.StartGame("srv://x").Ok);
        exits = true;
        Assert.NotNull(await b.WhenGameExitsAsync().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(moves);
    }

    [Fact]
    public async Task AWatchOfAGameTheLauncherDidNotStartDoesNotMoveTheWindow()
    {
        var b = Bridge();
        running = true; // started by something else: found by its exe, never minimized
        var watch = b.WhenGameExitsAsync();
        running = false;
        await watch.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(moves);
    }

    [Fact]
    public async Task ARefusedSecondStartBeforeTheFirstWatchBeginsStillBringsTheWindowBack()
    {
        var b = Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal("Launch.LeftOver", b.StartGame("srv://x").Error); // refused: no window, no move; the attempt count is now 2
        Assert.Equal([true], moves);
        var watch = b.WhenGameExitsAsync(); // the page's continuation of the first start runs only now
        exits = true;
        await watch.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([true, false], moves);
    }

    [Fact]
    public async Task ASecondStartThatIsRefusedWhileTheGameRunsKeepsTheWatchOfTheFirst()
    {
        var b = Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var watch = b.WhenGameExitsAsync();
        Assert.Equal("Launch.LeftOver", b.StartGame("srv://x").Error);
        Assert.Equal([true], moves);
        exits = true;
        await watch.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([true, false], moves);
    }

    [Fact]
    public async Task OverlappingStartsRestoreOnceAndTheOlderWatchNeverUndoesTheNewerMinimize()
    {
        var b = Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        exits = true; // the first game ends and its process is gone before the second start...
        running = false;
        Assert.True(b.StartGame("srv://x").Ok); // ...which minimizes again and takes over the window
        Assert.Equal([true, true], moves);
        exits = true; // the second game ends too
        // the first start's continuation takes the process held (the second's); the second finds none held
        await b.WhenGameExitsAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([true, true, false], moves);
        running = false;
        await b.WhenGameExitsAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([true, true, false], moves); // once
    }

    [Fact]
    public async Task TheRetryWithoutSteamMinimizesOnceAndRestoresOnce()
    {
        var launches = 0;
        var b = new LauncherBridge(() => new(dir, exe), new MockLauncherBridge(NullLogger<MockLauncherBridge>.Instance), _ => running,
            _ => launches++ == 0 ? new GameProcess(() => false, () => LauncherBridge.SteamMissing) : Process(), LauncherFakes.Signed, null, poll: TimeSpan.FromMilliseconds(1), quitWithin: TimeSpan.FromMilliseconds(50),
            minimizeLauncher: () => true, launcherWindow: m => moves.Add(m));
        Assert.True(b.StartGame("srv://x").Ok);
        Assert.Equal(2, launches);
        Assert.Equal([true], moves); // after the retry, never for the quit game
        exits = true;
        await b.WhenGameExitsAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([true, false], moves);
    }

    [Fact]
    public void TheCloseQuestionOfAnAutoMinimizedMaximizedWindowKeepsItMaximizedForTheFinalRestore()
    {
        var w = new GameWindow(maximized: true);
        w.Changed(WindowState.Minimized); // the start minimized it
        w.Asking = true;
        var shown = w.ForQuestion(WindowState.Minimized);
        Assert.Equal(WindowState.Maximized, shown);
        w.Changed(shown); // the window's StateChanged
        Assert.Equal(WindowState.Minimized, w.Answered()); // No, the game still runs
        w.Changed(WindowState.Minimized);
        Assert.Equal(WindowState.Maximized, w.Restore(WindowState.Minimized)); // the game closes
    }

    [Fact]
    public void AGameThatClosesWhileTheQuestionIsOpenKeepsTheWindowVisibleWhateverTheAnswerIsNo()
    {
        var w = new GameWindow();
        w.Asking = true;
        Assert.Null(w.Restore(WindowState.Normal)); // held until the answer
        Assert.Null(w.Answered()); // No: the exit dialog is waiting in this window, it stays
        Assert.False(w.Asking);
        Assert.Equal(WindowState.Normal, w.Restore(WindowState.Minimized)); // nothing is held any more
    }

    [Fact]
    public void ANoBeforeTheGameClosesMinimizesAndTheExitThenRestores()
    {
        var w = new GameWindow();
        w.Asking = true;
        Assert.Equal(WindowState.Minimized, w.Answered());
        Assert.Equal(WindowState.Normal, w.Restore(WindowState.Minimized));
    }

    [Theory]
    [InlineData(WindowState.Minimized, true, WindowState.Maximized)]
    [InlineData(WindowState.Minimized, false, WindowState.Normal)]
    [InlineData(WindowState.Normal, true, WindowState.Normal)] // restored by hand: it stays
    [InlineData(WindowState.Maximized, false, WindowState.Maximized)]
    public void TheWindowGoesBackToTheStateItHadBeforeTheStart(WindowState now, bool wasMaximized, WindowState expected) =>
        Assert.Equal(expected, GameWindow.Back(now, wasMaximized));
}
