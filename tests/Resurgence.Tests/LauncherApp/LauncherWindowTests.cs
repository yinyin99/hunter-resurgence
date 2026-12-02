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
        _ => startFails ? null : Process(), LauncherFakes.Signed, null, poll: TimeSpan.FromMilliseconds(1), leftOverWithin: TimeSpan.FromMilliseconds(20),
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
    public async Task ASecondStartThatIsRefusedWhileTheGameRunsKeepsTheWatchOfTheFirst()
    {
        var b = Bridge();
        Assert.True(b.StartGame("srv://x").Ok);
        var watch = b.WhenGameExitsAsync();
        Assert.Equal("Launch.LeftOver", b.StartGame("srv://x").Error); // refused: no window, no move
        Assert.Equal([true], moves);
        exits = true;
        await watch.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([true, false], moves);
    }

    [Theory]
    [InlineData(WindowState.Minimized, true, WindowState.Maximized)]
    [InlineData(WindowState.Minimized, false, WindowState.Normal)]
    [InlineData(WindowState.Normal, true, WindowState.Normal)] // restored by hand: it stays
    [InlineData(WindowState.Maximized, false, WindowState.Maximized)]
    public void TheWindowGoesBackToTheStateItHadBeforeTheStart(WindowState now, bool wasMaximized, WindowState expected) =>
        Assert.Equal(expected, MainWindow.Back(now, wasMaximized));
}
