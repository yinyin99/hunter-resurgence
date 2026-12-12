using Resurgence.Launcher;
using Resurgence.Services;

namespace Resurgence.Tests.LauncherApp;

/// <summary>#1710: the game's gamma ramp on the display while a Borderless or Windowed game is in front; a fake display and a fake window stand in for Windows.</summary>
public sealed class GammaTests : IDisposable
{
    sealed class FakeDisplays : IDisplayRamp
    {
        public readonly Dictionary<string, ushort[]> Ramps = new() { ["D1"] = Own(), ["D2"] = Own() };
        public string Where = "D1"; // the display the game's window is on
        public bool Accept = true;
        public int Sets;
        public string? Display(nint window) => Where;
        public ushort[]? Get(string display) => Ramps.TryGetValue(display, out var r) ? [.. r] : null;
        public bool Set(string display, ushort[] ramp) { if (!Accept || !Ramps.ContainsKey(display)) return false; Sets++; Ramps[display] = [.. ramp]; return true; }
    }

    // the display's own ramp: not a plain gamma curve, so that a restore of the wrong ramp shows
    static ushort[] Own() { var r = Gamma.Ramp(50); r[10] = 9; return r; }

    readonly TempDir tmp = new("gamma-");
    readonly FakeDisplays display = new();
    readonly Prefs prefs = new();
    int saved;
    readonly Gamma gamma;

    public GammaTests() => gamma = new(display, prefs, () => saved++);
    public void Dispose() => tmp.Dispose();

    [Fact]
    public void TheRampIsTheGamesOwnForTheSliderValue()
    {
        Assert.Equal(new ushort[] { 0, 85, 12475, 28660, 48962, 65535 }, new[] { 0, 1, 64, 128, 200, 255 }.Select(i => Gamma.Ramp(0)[i])); // gamma 1.2
        Assert.Equal(new ushort[] { 0, 778, 21686, 37758, 53959, 65535 }, new[] { 0, 1, 64, 128, 200, 255 }.Select(i => Gamma.Ramp(100)[i])); // gamma 0.8
        Assert.Equal(Enumerable.Range(0, 256).Select(i => (ushort)(i * 257)), Gamma.Ramp(50).Take(256)); // gamma 1.0: no correction
    }

    [Fact]
    public void EveryRampIsMonotonicTheSameInAllThreeChannelsAndWithinWhatWindowsAccepts()
    {
        for (var value = 0; value <= 100; value++)
        {
            var r = Gamma.Ramp(value);
            Assert.Equal(768, r.Length);
            for (var c = 0; c < 3; c++)
                for (var i = 0; i < 256; i++)
                {
                    Assert.Equal(r[i], r[c * 256 + i]);
                    if (i > 0) Assert.True(r[c * 256 + i] >= r[c * 256 + i - 1], $"value {value}, entry {i}");
                    // SetDeviceGammaRamp refuses a ramp that is more than 32768 away from the linear one at any entry
                    Assert.True(Math.Abs(r[c * 256 + i] - i * 257) < 32768, $"value {value}, entry {i}");
                }
        }
        Assert.True(Gamma.Ramp(0)[128] < Gamma.Ramp(50)[128] && Gamma.Ramp(50)[128] < Gamma.Ramp(100)[128]); // the slider up is brighter
    }

    [Fact]
    public void TheValueIsTheOptionsFilesGammaKeyAndAFileThatCannotBeReadIsNoValue()
    {
        var file = Path.Combine(tmp.Path, "options.bin");
        File.WriteAllText(file, "<value name=\"fake_MasterVolume\" type=\"int\">70</value>\n<value name=\"fake_Gamma\" type=\"int\">80</value>\n<value name=\"fake_Other\" type=\"int\">1</value>\n");
        Assert.Equal(80, Gamma.Read(file));
        File.WriteAllText(file, "<value name=\"fake_Gamma\" type=\"int\">250</value>\n");
        Assert.Equal(100, Gamma.Read(file));
        File.WriteAllText(file, "<value name=\"fake_MasterVolume\" type=\"int\">70</value>\n");
        Assert.Null(Gamma.Read(file));
        Assert.Null(Gamma.Read(Path.Combine(tmp.Path, "missing.bin")));
        Assert.Null(Gamma.Read(null));
    }

    [Theory]
    [InlineData(DisplayMode.Borderless, true)]
    [InlineData(DisplayMode.Windowed, true)]
    [InlineData(DisplayMode.Fullscreen, false)] // the game's own gamma ramp works there: no double correction
    [InlineData(null, false)]
    public void OnlyAWindowedGameGetsTheRamp(DisplayMode? mode, bool applies) => Assert.Equal(applies, Gamma.Applies(mode));

    [Fact]
    public void TheRampIsAppliedInFrontWithTheOriginalKeptAndPutBackWhenTheGameLeavesTheFront()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 100);
        Assert.Equal(Gamma.Ramp(100), display.Ramps["D1"]);
        Assert.Equal(own, display.Ramps["D2"]); // the other display is left alone
        Assert.Equal("D1", prefs.GammaOriginal!.Display);
        Assert.Equal(1, saved);

        gamma.Tick(7, true, 100);
        Assert.Equal(1, display.Sets); // nothing again while it is as wanted

        gamma.Tick(7, false, 100); // Alt+Tab
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Null(prefs.GammaOriginal);

        gamma.Tick(7, true, 100); // and back: the original is the display's own, not our ramp
        Assert.Equal(Gamma.Ramp(100), display.Ramps["D1"]);
        gamma.Tick(0, true, 100); // the window is gone
        Assert.Equal(own, display.Ramps["D1"]);
    }

    [Fact]
    public void ASliderMovedInGameChangesTheRampAndTheMiddleIsNoCorrection()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 0);
        gamma.Tick(7, true, 20);
        Assert.Equal(Gamma.Ramp(20), display.Ramps["D1"]);
        gamma.Tick(7, true, 50);
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Null(prefs.GammaOriginal);
        gamma.Tick(7, true, null); // no value at all: no correction either
        Assert.Equal(own, display.Ramps["D1"]);
    }

    [Fact]
    public void ARampSomethingResetIsAppliedAgainAndAWindowOnAnotherDisplayMovesTheRamp()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 80);
        display.Ramps["D1"] = own; // a driver or a display change reset it
        gamma.Tick(7, true, 80);
        Assert.Equal(Gamma.Ramp(80), display.Ramps["D1"]);

        display.Where = "D2";
        gamma.Tick(7, true, 80);
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Equal(Gamma.Ramp(80), display.Ramps["D2"]);
        Assert.Equal("D2", prefs.GammaOriginal!.Display);
    }

    [Fact]
    public void WithoutAForegroundWindowNothingChanges()
    {
        gamma.Tick(7, true, 80);
        gamma.Tick(7, null, 80); // the lock screen
        gamma.Tick(0, null, null);
        Assert.Equal(Gamma.Ramp(80), display.Ramps["D1"]);
        Assert.NotNull(prefs.GammaOriginal);
    }

    [Fact]
    public void ARampTheDisplayRefusesLeavesTheDisplayAndTheRecordClean()
    {
        display.Accept = false;
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 80);
        gamma.Tick(7, true, 80);
        Assert.Equal(0, display.Sets);
        gamma.Restore();
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Null(prefs.GammaOriginal);
    }

    [Fact]
    public void ARampLeftByALauncherThatWasKilledIsPutBackAtTheNextStartAndNeverTakenForTheOriginal()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 100);
        // the launcher is killed here: its prefs file has the original, the display has the tinted ramp
        var next = new Prefs { GammaOriginal = prefs.GammaOriginal };
        new Gamma(display, next, () => { }).Restore();
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Null(next.GammaOriginal);
        new Gamma(display, next, () => { }).Restore(); // nothing left: nothing done
        Assert.Equal(2, display.Sets);

        // a damaged record is dropped, the display is not touched
        var bad = new Prefs { GammaOriginal = new("D1", "not base64") };
        new Gamma(display, bad, () => { }).Restore();
        Assert.Null(bad.GammaOriginal);
        Assert.Equal(2, display.Sets);
    }

    sealed class FakeWindow : IGameWindow
    {
        public nint Window = 7;
        public bool Front = true;
        public nint Find(int pid) => pid == 42 ? Window : 0;
        public bool? Foreground(nint window, out nint front) { front = 0; return Front; }
        public bool Framed(nint window) => false;
        public bool Covers(nint window) => false;
        public void Unframe(nint window, bool resize) { }
        public void Background(nint window, nint front) { }
        public void Fullscreen(nint window) { }
    }

    [Fact]
    public async Task TheLoopAppliesWhileTheGameRunsAndRestoresWhenItEndsEvenWhenItsWindowStaysInFront()
    {
        var own = display.Ramps["D1"];
        var w = new FakeWindow();
        var checks = 0;
        var value = 100;
        var seen = new List<bool>();
        await Gamma.KeepAsync(w, gamma, () => value, 42, () =>
        {
            seen.Add(display.Ramps["D1"].AsSpan().SequenceEqual(Gamma.Ramp(100)));
            return ++checks < 4;
        }, TimeSpan.Zero);
        Assert.Equal([false, true, true, true], seen); // applied at the first look, from the second check on
        Assert.Equal(own, display.Ramps["D1"]); // the game ended: back
        Assert.Null(prefs.GammaOriginal);
    }

    [Fact]
    public async Task ASliderValueThatCannotBeReadForAMomentKeepsTheLastOne()
    {
        var w = new FakeWindow();
        var checks = 0;
        var reads = new int?[] { 100, null, null };
        var seen = new List<bool>();
        await Gamma.KeepAsync(w, gamma, () => reads[Math.Max(checks - 1, 0)], 42, () =>
        {
            seen.Add(display.Ramps["D1"].AsSpan().SequenceEqual(Gamma.Ramp(100)));
            return ++checks < 3;
        }, TimeSpan.Zero);
        Assert.Equal([false, true, true], seen);
    }
}
