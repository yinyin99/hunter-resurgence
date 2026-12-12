using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>#1710: the game's gamma ramp on the display while a Borderless or Windowed game is in front; a fake display and a fake window stand in for Windows.</summary>
public sealed class GammaTests : IDisposable
{
    sealed class FakeDisplays : IDisplayRamp
    {
        public readonly Dictionary<string, ushort[]> Ramps = new() { ["D1"] = Own(), ["D2"] = Own() };
        public string Where = "D1"; // the display the game's window is on
        public bool Accept = true; // false: Set is refused
        public bool Ignore; // true: Set says yes and changes nothing
        public bool Unreadable; // Get fails
        public int Sets, SetCalls;
        public string? Display(nint window) => Where;
        public ushort[]? Get(string display) => !Unreadable && Ramps.TryGetValue(display, out var r) ? [.. r] : null;
        public bool Set(string display, ushort[] ramp)
        {
            SetCalls++;
            if (!Accept || !Ramps.ContainsKey(display)) return false;
            if (Ignore) return true;
            Sets++;
            Ramps[display] = [.. ramp];
            return true;
        }
    }

    // the display's own ramp: not a plain gamma curve, so that a restore of the wrong ramp shows
    static ushort[] Own() { var r = Gamma.Ramp(50); r[10] = 9; return r; }

    readonly TempDir tmp = new("gamma-");
    readonly FakeDisplays display = new();
    readonly Prefs prefs = new();
    readonly Gamma gamma;

    public GammaTests() => gamma = new(display, prefs, () => true);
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

    ushort[] Ramp(int value) => Gamma.Ramp(value);

    [Fact]
    public void TheRampIsAppliedInFrontWithTheOriginalKeptAndPutBackWhenTheGameLeavesTheFront()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 100);
        Assert.Equal(Ramp(100), display.Ramps["D1"]);
        Assert.Equal(own, display.Ramps["D2"]); // the other display is left alone
        Assert.Equal("D1", prefs.GammaOriginal!.Display);

        gamma.Tick(7, true, 100);
        Assert.Equal(1, display.Sets); // nothing again while it is as wanted

        gamma.Tick(7, false, 100); // Alt+Tab
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Null(prefs.GammaOriginal);

        gamma.Tick(7, true, 100); // and back: the original is the display's own, not our ramp
        Assert.Equal(Ramp(100), display.Ramps["D1"]);
        gamma.Tick(0, true, 100); // the window is gone
        Assert.Equal(own, display.Ramps["D1"]);
    }

    [Fact]
    public void ASliderMovedInGameChangesTheRampAndTheMiddleIsNoCorrection()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 0);
        gamma.Tick(7, true, 20);
        Assert.Equal(Ramp(20), display.Ramps["D1"]);
        Assert.Equal(2, display.Sets);
        gamma.Tick(7, true, 20);
        gamma.Tick(7, true, 20);
        Assert.Equal(2, display.Sets); // an unchanged slider changes nothing
        gamma.Tick(7, true, 50);
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Null(prefs.GammaOriginal);
        gamma.Tick(7, true, 30);
        gamma.Tick(7, true, null); // no value at all: no correction either
        Assert.Equal(own, display.Ramps["D1"]);
    }

    [Fact]
    public void ARampResetToTheDisplaysOwnIsAppliedAgainButAnotherCalibrationIsNeverFoughtOrUndone()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 80);
        display.Ramps["D1"] = own; // a driver or a display change reset it
        gamma.Tick(7, true, 80);
        Assert.Equal(Ramp(80), display.Ramps["D1"]);

        // a colour tool installs its own profile: a third ramp, neither ours nor the original
        var third = Gamma.Ramp(10);
        display.Ramps["D1"] = third;
        var sets = display.Sets;
        for (var i = 0; i < 3; i++) gamma.Tick(7, true, 80);
        Assert.Equal(sets, display.Sets);
        Assert.Equal(third, display.Ramps["D1"]);
        Assert.Null(prefs.GammaOriginal); // not ours: nothing to put back
        gamma.Tick(7, false, 80);
        gamma.Restore();
        Assert.Equal(third, display.Ramps["D1"]); // neither at Alt+Tab nor at the end
        Assert.Equal(sets, display.Sets);

        gamma.Tick(7, true, 80); // back in front: the third ramp is the display's now
        Assert.Equal(Ramp(80), display.Ramps["D1"]);
        gamma.Restore();
        Assert.Equal(third, display.Ramps["D1"]);
    }

    [Fact]
    public void AWindowOnAnotherDisplayMovesTheRamp()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 80);
        display.Where = "D2";
        gamma.Tick(7, true, 80);
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Equal(Ramp(80), display.Ramps["D2"]);
        Assert.Equal("D2", prefs.GammaOriginal!.Display);
    }

    [Fact]
    public void WithoutAForegroundWindowTheScreenIsReleasedAndAppliedAgainOnlyWhenTheGameIsInFront()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 80);
        gamma.Tick(7, false, 80); // the lock screen or a secure desktop: no foreground window is not the game in front
        Assert.Equal(own, display.Ramps["D1"]);
        gamma.Tick(0, false, null);
        Assert.Equal(own, display.Ramps["D1"]);
        gamma.Tick(7, true, 80);
        Assert.Equal(Ramp(80), display.Ramps["D1"]);
    }

    [Fact]
    public void TheDisplayIsNotTouchedWhenTheOriginalCannotBeSavedAndKeptWhenItWasSaved()
    {
        var path = Path.Combine(tmp.Path, "launcher.json");
        Directory.CreateDirectory(path); // a save over a folder fails, as a launcher.json that cannot be written does
        bool Save()
        {
            try { prefs.Save(path); return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
        var g = new Gamma(display, prefs, Save);
        var own = display.Ramps["D1"];
        for (var i = 0; i < 3; i++) g.Tick(7, true, 80);
        Assert.Equal(0, display.SetCalls);
        Assert.Null(prefs.GammaOriginal);

        g.Tick(7, false, 80); // out of front and back in front, with the file writable now
        Directory.Delete(path);
        g.Tick(7, true, 80);
        Assert.Equal(Ramp(80), display.Ramps["D1"]);

        // the launcher is killed: a fresh read of launcher.json holds the original, and the next one puts it back
        var next = Prefs.Load(path);
        new Gamma(display, next, () => true).Restore();
        Assert.Equal(own, display.Ramps["D1"]);
    }

    [Fact]
    public void ARestoreThatDoesNotTakeKeepsTheOriginalAndNeverTakesTheTintedRampForIt()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 80);
        var original = prefs.GammaOriginal;

        display.Accept = false;
        gamma.Tick(7, false, 80); // Alt+Tab, and the display refuses the restore
        Assert.Equal(Ramp(80), display.Ramps["D1"]);
        Assert.Equal(original, prefs.GammaOriginal);
        gamma.Tick(7, true, 80); // back in front: the record is still the original
        Assert.Equal(original, prefs.GammaOriginal);

        display.Accept = true;
        gamma.Tick(7, false, 80);
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Null(prefs.GammaOriginal);
    }

    [Fact]
    public void ARestoreThatWindowsAcceptsAndIgnoresIsNotTakenForDone()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 80);
        display.Ignore = true;
        gamma.Restore();
        Assert.NotNull(prefs.GammaOriginal);
        Assert.Equal(Ramp(80), display.Ramps["D1"]);
        display.Ignore = false;
        gamma.Restore();
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Null(prefs.GammaOriginal);
    }

    [Fact]
    public void AWindowThatMovesToAnotherDisplayWaitsForTheFirstRestoreAndARestoreThatKeepsFailingStopsBeingTried()
    {
        gamma.Tick(7, true, 80);
        display.Accept = false;
        display.Where = "D2";
        var calls = display.SetCalls;
        for (var i = 0; i < 20; i++) gamma.Tick(7, true, 80);
        Assert.Equal("D1", prefs.GammaOriginal!.Display); // D1 is not abandoned, D2 is not tinted
        Assert.Equal(Own(), display.Ramps["D2"]);
        Assert.Equal(calls + 5, display.SetCalls); // five tries, once a second, then it waits for the next start or the close
        display.Accept = true;
        gamma.Restore();
        Assert.Null(prefs.GammaOriginal);
        Assert.Equal(Own(), display.Ramps["D1"]);
    }

    [Theory]
    [InlineData(false, false)] // Windows refuses the ramp
    [InlineData(true, false)] // it says yes and changes nothing
    [InlineData(false, true)] // the display's ramp cannot be read
    public void ADisplayThatRefusesIgnoresOrCannotBeReadIsLeftAloneAndNotTriedEverySecond(bool ignore, bool unreadable)
    {
        display.Accept = ignore;
        display.Ignore = ignore;
        display.Unreadable = unreadable;
        for (var i = 0; i < 5; i++) gamma.Tick(7, true, 80);
        Assert.True(display.SetCalls <= 1);
        Assert.Equal(Own(), display.Ramps["D1"]);
        if (!unreadable) Assert.Null(prefs.GammaOriginal); // nothing of the launcher's is on the display
        gamma.Tick(7, false, 80);
        display.Accept = true;
        display.Ignore = display.Unreadable = false;
        gamma.Tick(7, true, 80); // the game leaves the front and comes back: tried again
        Assert.Equal(Ramp(80), display.Ramps["D1"]);
    }

    [Fact]
    public void AfterTheLauncherClosesNoTickSetsTheRampAgain()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 80);
        gamma.Stop();
        Assert.Equal(own, display.Ramps["D1"]);
        gamma.Tick(7, true, 80); // a worker that had looked at the foreground before the close
        Assert.Equal(own, display.Ramps["D1"]);
        Assert.Null(prefs.GammaOriginal);
    }

    [Fact]
    public void ARampLeftByALauncherThatWasKilledIsPutBackAtTheNextStartOnlyWhileItIsStillThere()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 100);
        // the launcher is killed here: its launcher.json has the record, the display has the tinted ramp
        var left = prefs.GammaOriginal;
        new Gamma(display, new Prefs { GammaOriginal = left }, () => true).Restore();
        Assert.Equal(own, display.Ramps["D1"]);

        // the display was recalibrated while the launcher was down: that ramp is not ours to change
        var third = Gamma.Ramp(10);
        display.Ramps["D1"] = third;
        var next = new Prefs { GammaOriginal = left };
        var sets = display.Sets;
        new Gamma(display, next, () => true).Restore();
        Assert.Equal(third, display.Ramps["D1"]);
        Assert.Equal(sets, display.Sets);
        Assert.Null(next.GammaOriginal);

        // reset by Windows to its own meanwhile: nothing to write, and nothing left over
        display.Ramps["D1"] = own;
        next = new Prefs { GammaOriginal = left };
        new Gamma(display, next, () => true).Restore();
        Assert.Equal(sets, display.Sets);
        Assert.Null(next.GammaOriginal);
    }

    [Theory]
    [InlineData("{\"gamma_original\":{}}")]
    [InlineData("{\"gamma_original\":{\"display\":\"D1\"}}")]
    [InlineData("{\"gamma_original\":{\"display\":\"D1\",\"ramp\":\"AAAA\",\"applied\":\"AAAA\"}}")]
    [InlineData("{\"gamma_original\":{\"display\":\"D1\",\"ramp\":null,\"applied\":\"x\"}}")]
    public void AMalformedRecordInLauncherJsonIsDroppedWithoutTouchingTheDisplayOrFailingTheStart(string json)
    {
        var path = Path.Combine(tmp.Path, "launcher.json");
        File.WriteAllText(path, json);
        var loaded = Prefs.Load(path);
        new Gamma(display, loaded, () => true).Restore();
        Assert.Null(loaded.GammaOriginal);
        Assert.Equal(0, display.SetCalls);
    }

    [Fact]
    public void ARecordWithoutADisplayNameIsDroppedEvenWithValidRamps()
    {
        var own = display.Ramps["D1"];
        gamma.Tick(7, true, 100);
        var good = prefs.GammaOriginal!;
        var loaded = new Prefs { GammaOriginal = good with { Display = null! } };
        new Gamma(display, loaded, () => true).Restore();
        Assert.Null(loaded.GammaOriginal);
        Assert.Equal(Ramp(100), display.Ramps["D1"]);
        Assert.NotEqual(own, display.Ramps["D1"]);
    }

    sealed class FakeWindow : IGameWindow
    {
        public nint Window = 7;
        public bool? Front = true; // null: no foreground window
        public nint Find(int pid) => pid == 42 ? Window : 0;
        public bool? Foreground(nint window, out nint front) { front = 0; return Front; }
        public bool Framed(nint window) => false;
        public bool Covers(nint window) => false;
        public void Unframe(nint window, bool resize) { }
        public void Background(nint window, nint front) { }
        public void Fullscreen(nint window) { }
    }

    [Fact]
    public async Task TheLoopAppliesWhileTheGameRunsAndRestoresWhenItEnds()
    {
        var own = display.Ramps["D1"];
        var w = new FakeWindow();
        var checks = 0;
        var seen = new List<bool>();
        await Gamma.KeepAsync(w, gamma, () => 100, 42, () =>
        {
            seen.Add(display.Ramps["D1"].AsSpan().SequenceEqual(Ramp(100)));
            return ++checks < 4;
        }, TimeSpan.Zero);
        Assert.Equal([false, true, true, true], seen); // applied at the first look, from the second check on
        Assert.Equal(own, display.Ramps["D1"]); // the game ended: back
        Assert.Null(prefs.GammaOriginal);
    }

    [Fact]
    public async Task ALockScreenInTheLoopReleasesTheScreenAndTheGameInFrontAppliesAgain()
    {
        var w = new FakeWindow();
        var checks = 0;
        var seen = new List<bool>();
        await Gamma.KeepAsync(w, gamma, () => 100, 42, () =>
        {
            seen.Add(display.Ramps["D1"].AsSpan().SequenceEqual(Ramp(100)));
            if (checks == 1) w.Front = null;
            if (checks == 2) w.Front = true;
            return ++checks < 5;
        }, TimeSpan.Zero);
        Assert.Equal([false, true, false, true, true], seen);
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
            seen.Add(display.Ramps["D1"].AsSpan().SequenceEqual(Ramp(100)));
            return ++checks < 3;
        }, TimeSpan.Zero);
        Assert.Equal([false, true, true], seen);
    }
}
