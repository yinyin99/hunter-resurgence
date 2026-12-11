using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>#810: the borderless display mode keeps the game's window borderless while it runs; a fake stands in for the window.</summary>
public class BorderlessTests
{
    sealed class FakeWindow : IGameWindow
    {
        public nint Window; // 0 until the game's window appears
        public bool Frame = true;
        public bool Front = true; // the game is the foreground window
        public int Unframed, Pid, Backgrounded, Fullscreened;
        public bool Minimized; // shown minimized: neither framed nor covering its monitor
        public bool Covers(nint window) => window == Window && !Frame && !Minimized;
        public List<(nint Window, bool Resize)> Unframes = [];
        public nint Find(int pid) { Pid = pid; return Window; }
        public bool Framed(nint window) => window == Window && Frame;
        public void Unframe(nint window, bool resize) { Unframed++; Unframes.Add((window, resize)); Frame = false; }
        public bool NoFront; // no foreground window (secure desktop, lock screen)
        public nint Other = 100, Behind; // the window the player went to; the window the game was placed behind
        public bool? Foreground(nint window, out nint front) { front = NoFront ? 0 : Front ? window : Other; return NoFront ? null : window == Window && Front; }
        public void Background(nint window, nint front) { Backgrounded++; Behind = front; }
        public void Fullscreen(nint window) => Fullscreened++;
    }

    [Fact]
    public async Task TheWindowIsMadeBorderlessWhenItAppearsAndAgainWhenItGetsItsFrameBack()
    {
        var w = new FakeWindow();
        var checks = 0;
        // one answer per check: the game runs without a window, its window appears, it stays borderless, the game puts its frame back, then it exits
        await Borderless.KeepAsync(w, 42, () => ++checks switch
        {
            1 => true,
            2 => (w.Window = 7) != 0,
            3 => w.Unframed == 1,
            4 => w.Unframed == 1 && (w.Frame = true),
            5 => w.Unframed == 2,
            _ => false,
        }, TimeSpan.Zero);
        Assert.Equal((2, 42, 6), (w.Unframed, w.Pid, checks));
    }

    [Fact]
    public async Task TheGameIsToldItsWindowWasResizedOnceAndOnlyItsFirstWindow()
    {
        // without it the game's picture keeps the framed window's size, stretched (blurred) over the monitor. After the resize the game puts its frame back:
        // resizing again would reset its graphics device every second. Another window of the game (8) is made borderless but never told, nor is the first one (7) again.
        var w = new FakeWindow { Window = 7 };
        var checks = 0;
        await Borderless.KeepAsync(w, 42, () => ++checks switch
        {
            1 => true,
            2 => w.Frame = true,
            3 => (w.Window = 8) != 0 && (w.Frame = true),
            4 => (w.Window = 7) != 0 && (w.Frame = true),
            _ => false,
        }, TimeSpan.Zero);
        Assert.Equal(new (nint, bool)[] { (7, true), (7, false), (8, false), (7, false) }, w.Unframes);
    }

    [Fact]
    public async Task InTheBackgroundTheTaskbarShowsAndTheLoopDoesNotCoverItAgain()
    {
        var w = new FakeWindow { Window = 7 };
        var checks = 0;
        // in front the window is made borderless, behind another window it is let go once, a frame it gets back there is left alone, and in front again it is made borderless again
        await Borderless.KeepAsync(w, 42, () => ++checks switch
        {
            1 => true,
            2 => w.Unframed == 1 && !(w.Front = false),
            3 => (w.Backgrounded, w.Unframed) == (1, 1) && (w.Frame = true),
            4 => (w.Backgrounded, w.Unframed) == (1, 1) && (w.Front = true),
            5 => (w.Backgrounded, w.Unframed, w.Fullscreened) == (1, 2, 0),
            _ => false,
        }, TimeSpan.Zero);
        Assert.Equal((1, 2, 0), (w.Backgrounded, w.Unframed, w.Fullscreened));
    }

    [Fact]
    public async Task BackInFrontTheWindowIsFullScreenAgainWithoutBeingResized()
    {
        var w = new FakeWindow { Window = 7, Frame = false };
        var checks = 0;
        await Borderless.KeepAsync(w, 42, () => ++checks switch
        {
            1 => !(w.Front = false),
            2 => w.Backgrounded == 1,
            3 => w.Front = true,
            4 => w.Front,
            _ => false,
        }, TimeSpan.Zero);
        Assert.Equal((1, 1, 0), (w.Backgrounded, w.Fullscreened, w.Unframed));
    }

    [Fact]
    public async Task AWindowThatStartsFramelessIsMarkedFullScreenAtOnceAndNeverResizedWhenItGetsItsFrameBack()
    {
        // the frameless start patch: nothing to remove at the start, and the device already has the monitor's size, so a frame the game puts back is removed without telling it again
        var w = new FakeWindow { Window = 7, Frame = false };
        var checks = 0;
        await Borderless.KeepAsync(w, 42, () => ++checks switch
        {
            1 => true,
            2 => w.Fullscreened == 1 && (w.Frame = true),
            3 => w.Unframed == 1,
            _ => false,
        }, TimeSpan.Zero);
        Assert.Equal((1, 1), (w.Fullscreened, w.Unframed));
        Assert.Equal(new (nint, bool)[] { (7, false) }, w.Unframes);
    }

    [Fact]
    public async Task AWindowThatAppearsInTheBackgroundIsMadeBorderlessAndLetGo()
    {
        var w = new FakeWindow { Window = 7, Front = false };
        var checks = 0;
        await Borderless.KeepAsync(w, 42, () => ++checks <= 2, TimeSpan.Zero);
        Assert.Equal((1, 1), (w.Unframed, w.Backgrounded));
    }

    [Fact]
    public async Task InTheBackgroundTheGameIsPlacedBehindTheWindowThePlayerWentTo()
    {
        var w = new FakeWindow { Window = 7, Frame = false, Front = false, Other = 55 };
        var checks = 0;
        await Borderless.KeepAsync(w, 42, () => ++checks <= 2, TimeSpan.Zero);
        Assert.Equal((1, (nint)55), (w.Backgrounded, w.Behind));
    }

    [Fact]
    public async Task WithoutAForegroundWindowNothingChanges()
    {
        var w = new FakeWindow { Window = 7, Frame = false, NoFront = true };
        var checks = 0;
        // a secure desktop (lock screen, UAC) has the foreground at the start: nothing is done (no full screen mark, no background); once the game is in front its frameless window is marked full screen
        // once, a secure desktop again and the game in front again change nothing more
        await Borderless.KeepAsync(w, 42, () => ++checks switch
        {
            1 => true,
            2 => w.Fullscreened == 0 && !(w.NoFront = false),
            3 => w.Fullscreened == 1 && (w.NoFront = true),
            4 => w.Fullscreened == 1 && !(w.NoFront = false),
            _ => false,
        }, TimeSpan.Zero);
        Assert.Equal((0, 1, 0, 5), (w.Backgrounded, w.Fullscreened, w.Unframed, checks)); // all four passes ran, as the checks above saw
    }

    [Fact]
    public async Task AMinimizedFramelessWindowIsNotTakenForOneThatCoversItsMonitor()
    {
        // minimized when first seen: not marked full screen and not counted as told; restored with its frame back it is unframed and the game is told, as for any first window
        var w = new FakeWindow { Window = 7, Frame = false, Minimized = true };
        var checks = 0;
        await Borderless.KeepAsync(w, 42, () => ++checks switch
        {
            1 => true,
            2 => w.Fullscreened == 0 && !(w.Minimized = false) && (w.Frame = true),
            3 => w.Unframed == 1,
            _ => false,
        }, TimeSpan.Zero);
        Assert.Equal(new (nint, bool)[] { (7, true) }, w.Unframes);
        Assert.Equal(0, w.Fullscreened);
        Assert.Equal(4, checks);
    }
}
