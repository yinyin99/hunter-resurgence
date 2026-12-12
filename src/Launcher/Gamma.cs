using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Resurgence.Services;

namespace Resurgence.Launcher;

/// <summary>The Win32 side of the gamma ramp; a test uses a fake. A ramp is 3 x 256 entries: red, green, blue.</summary>
public interface IDisplayRamp
{
    /// <summary>The name of the display (monitor) the window is on; null when Windows does not say.</summary>
    string? Display(nint window);
    /// <summary>The display's ramp now; null when it cannot be read.</summary>
    ushort[]? Get(string display);
    /// <summary>Sets the display's ramp; false when Windows refuses it or the display is gone.</summary>
    bool Set(string display, ushort[] ramp);
}

/// <summary>What launcher.json keeps while the game's ramp is applied (<see cref="Prefs.GammaOriginal"/>): the display, the ramp it had (<see cref="Ramp"/>) and the one the launcher installed (<see cref="Applied"/>), each as base64 of 1536 bytes.
/// A record with a missing or malformed part is dropped when it is read (<see cref="Gamma.Restore"/>).</summary>
public sealed record GammaSaved(string Display, string Ramp, string Applied);

/// <summary>
/// #1710: the game applies its Gamma slider only as a Direct3D 9 gamma ramp, which Windows ignores for a window; so while a Borderless or Windowed game runs and is in front, the launcher sets the same ramp
/// on the display the game's window is on (GDI <c>SetDeviceGammaRamp</c>) and puts the display's own ramp back when the game is not in front (also when no window is in front: the lock screen), has ended, or the launcher closes.
/// The display's ramp is written to launcher.json first and the display is not touched when that fails; the record also holds the ramp the launcher installed, so the next launcher start puts the original back only
/// while the display still holds that ramp (a ramp something else installed meanwhile is left alone), and a record is deleted only once the original is read back from the display. Fullscreen (Exclusive) is the game's own:
/// the launcher does not start here for it (<see cref="GameFiles.StartsWindowed"/>). A display that refuses or cannot read a ramp, or whose ramp something else changed, is left alone until the game leaves the front.
/// ponytail: a colour-temperature tool that sets its ramp at the same moment as the launcher wins or loses by timing; HDR outputs are not detected (Windows documents the call as undefined there; a refused or ignored ramp is dropped as above).
/// </summary>
public sealed class Gamma(IDisplayRamp ramps, Prefs prefs, Func<bool> save, ILogger? log = null)
{
    /// <summary>The slider value that is no correction (gamma 1.0): the display is left alone, so a colour profile survives a game that has the slider in the middle.</summary>
    const int Neutral = 50;
    const int RampBytes = 3 * 256 * 2;
    /// <summary>How often a restore that did not take is tried again, once a second, while the game is not in front, before it waits for the launcher's next start or close.</summary>
    const int MaxRestoreFailures = 5;

    /// <summary>The key of the game's options file: <c>&lt;value name="&lt;Product&gt;_Gamma" type="int"&gt;0 to 100&lt;/value&gt;</c>.</summary>
    static readonly Regex Key = new("""<value name="[^"]*_Gamma" type="int">(\d+)</value>""");

    readonly object gate = new();
    bool stopped, held, warned;
    int restoreFailures;
    (int Value, ushort[] Ramp)? made; // the ramp of the last slider value seen
    ushort[]? installed; // what the display held after the launcher's last set
    int? installedValue;

    /// <summary>The slider value (0 to 100) of the options file; null when the file or the key is missing or the file cannot be read now (the game is writing it).</summary>
    public static int? Read(string? optionsFile)
    {
        if (optionsFile is null) return null;
        try { return Key.Match(System.Text.Encoding.Latin1.GetString(FileSwap.ReadAll(optionsFile))) is { Success: true } m && int.TryParse(m.Groups[1].ValueSpan, out var v) ? Math.Min(v, 100) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The ramp for the slider value: gamma = 1.2 - 0.4 * value / 100 (the game's own mapping, 1.2 at 0 down to 0.8 at 100), the same for red, green and blue.</summary>
    public static ushort[] Ramp(int value)
    {
        var gamma = 1.2 - 0.4 * value / 100;
        var ramp = new ushort[3 * 256];
        for (var i = 0; i < 256; i++) ramp[i] = ramp[256 + i] = ramp[512 + i] = (ushort)Math.Round(65535 * Math.Pow(i / 255.0, gamma), MidpointRounding.AwayFromZero);
        return ramp;
    }

    static string Encode(ushort[] ramp) => Convert.ToBase64String(MemoryMarshal.AsBytes(ramp.AsSpan()));

    static ushort[]? Decode(string? text)
    {
        var bytes = new byte[RampBytes];
        return text is not null && Convert.TryFromBase64String(text, bytes, out var n) && n == RampBytes ? MemoryMarshal.Cast<byte, ushort>(bytes.AsSpan()).ToArray() : null;
    }

    /// <summary>
    /// One look at the game: <paramref name="window"/> is its window (0 for none), <paramref name="foreground"/> whether it is in front (a lock screen or secure desktop is not), <paramref name="value"/> the slider value
    /// (null: unknown). The ramp is applied while the window is in front on its display and the value is not <see cref="Neutral"/>, and the display's own is put back otherwise or when the window moved to another display.
    /// </summary>
    public void Tick(nint window, bool foreground, int? value)
    {
        lock (gate)
        {
            if (stopped) return;
            var display = foreground && window != 0 && value is not (null or Neutral) ? ramps.Display(window) : null;
            if (display is null) held = false;
            // a record that is still there is put back first, and no new original is taken while it is outstanding
            if (prefs.GammaOriginal is { } rec && rec.Display != display && !TryRestore(rec, false)) return;
            if (display is null || held) return;
            if (made is not { } m || m.Value != value) made = m = (value!.Value, Ramp(value.Value));
            var want = m.Ramp;
            if (prefs.GammaOriginal is not { } saved)
            {
                // the display's own ramp is saved before anything is changed
                if (ramps.Get(display) is not { } original) { Hold(display, "its ramp cannot be read"); return; }
                saved = new(display, Encode(original), Encode(want));
                prefs.GammaOriginal = saved;
                if (!save()) { prefs.GammaOriginal = null; Hold(display, "launcher.json cannot be written"); return; }
                Install(display, original, want, saved, value!.Value);
                return;
            }
            var own = Decode(saved.Ramp)!;
            installed ??= Decode(saved.Applied);
            if (ramps.Get(display) is not { } now) { Hold(display, "its ramp cannot be read"); return; }
            if (installed is not null && now.AsSpan().SequenceEqual(installed))
            {
                if (installedValue != value) Install(display, own, want, saved, value!.Value); // the slider moved
            }
            else if (now.AsSpan().SequenceEqual(own)) Install(display, own, want, saved, value!.Value); // reset to the display's own ramp (a driver, a display change)
            else
            {
                // another ramp, installed by something else: not ours to change or to undo
                Drop();
                Hold(display, "another program changed its ramp");
            }
        }
    }

    void Install(string display, ushort[] own, ushort[] want, GammaSaved saved, int value)
    {
        var set = ramps.Set(display, want);
        var after = set ? ramps.Get(display) : null;
        if (after is null || after.AsSpan().SequenceEqual(own) && !want.AsSpan().SequenceEqual(own))
        {
            // refused, or accepted without a change (Windows documents that it may be): nothing of ours is on the display
            if (after is not null || !set) Drop();
            Hold(display, set ? "it ignored the ramp" : "Windows refused the ramp");
            return;
        }
        installed = after;
        installedValue = value;
        if (Encode(after) != saved.Applied) { prefs.GammaOriginal = saved with { Applied = Encode(after) }; save(); }
    }

    void Hold(string display, string why)
    {
        held = true;
        if (!warned) { warned = true; log?.LogWarning("The game's gamma ramp is not applied on {Display}: {Why}", display, why); }
    }

    void Drop()
    {
        prefs.GammaOriginal = null;
        installed = null;
        installedValue = null;
        save();
    }

    /// <summary>True when no record is left outstanding: the original is back (read back from the display), or there is nothing of the launcher's to undo (a damaged record, a display that is gone or that holds its own or another program's ramp).</summary>
    bool TryRestore(GammaSaved rec, bool force)
    {
        if (!force && restoreFailures >= MaxRestoreFailures) return false;
        var original = rec.Display is { Length: > 0 } ? Decode(rec.Ramp) : null;
        var applied = Decode(rec.Applied);
        if (original is null || applied is null)
        {
            log?.LogWarning("The saved gamma ramp record is damaged and dropped");
            Drop();
            return true;
        }
        if (ramps.Get(rec.Display) is not { } now || now.AsSpan().SequenceEqual(original) || !now.AsSpan().SequenceEqual(applied) && !(installed is not null && now.AsSpan().SequenceEqual(installed)))
        {
            Drop();
            return true;
        }
        ramps.Set(rec.Display, original);
        if (ramps.Get(rec.Display) is { } after && after.AsSpan().SequenceEqual(original))
        {
            restoreFailures = 0;
            Drop();
            return true;
        }
        if (restoreFailures++ == 0) log?.LogWarning("The gamma ramp of {Display} could not be put back; it is tried again", rec.Display);
        return false;
    }

    /// <summary>Puts the display's own ramp back, if one was applied (the game ended) or a launcher left one (its start). The record stays, for the next try, until the display is read back as it was.</summary>
    public void Restore()
    {
        lock (gate)
            if (prefs.GammaOriginal is { } rec) TryRestore(rec, true);
    }

    /// <summary>The launcher closes: the ramp is put back and nothing is written again, whatever a worker still looks at.</summary>
    public void Stop()
    {
        lock (gate)
        {
            stopped = true;
            if (prefs.GammaOriginal is { } rec) TryRestore(rec, true);
        }
    }

    /// <summary>
    /// Every <paramref name="step"/> while <paramref name="running"/>: looks after the game's ramp (<see cref="Tick"/>), re-reading <paramref name="value"/> each time so that a slider moved in game shows at once;
    /// a value that cannot be read now is the last one read. The display's own ramp is back when the game has ended (the process is gone, a crash too).
    /// </summary>
    public static async Task KeepAsync(IGameWindow windows, Gamma gamma, Func<int?> value, int pid, Func<bool> running, TimeSpan step)
    {
        int? v = null;
        try
        {
            while (running())
            {
                v = value() ?? v;
                var w = windows.Find(pid);
                gamma.Tick(w, w != 0 && windows.Foreground(w, out _) == true, v);
                await Task.Delay(step);
            }
        }
        finally { gamma.Restore(); }
    }

    public static readonly IDisplayRamp Win32 = new Win32Ramp();

    sealed class Win32Ramp : IDisplayRamp
    {
        const uint Nearest = 2; // MONITOR_DEFAULTTONEAREST
        static readonly nint PerMonitorV2 = -4; // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2: the window's place in physical pixels, whatever the launcher's own awareness

        public string? Display(nint window)
        {
            var before = SetThreadDpiAwarenessContext(PerMonitorV2);
            try
            {
                var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>() };
                return GetMonitorInfo(MonitorFromWindow(window, Nearest), ref info) ? info.Device : null;
            }
            finally { if (before != 0) SetThreadDpiAwarenessContext(before); }
        }

        public ushort[]? Get(string display) => OnDisplay(display, dc => { var ramp = new ushort[3 * 256]; return GetDeviceGammaRamp(dc, ramp) ? ramp : null; });

        public bool Set(string display, ushort[] ramp) => OnDisplay(display, dc => SetDeviceGammaRamp(dc, ramp));

        static T? OnDisplay<T>(string display, Func<nint, T> f)
        {
            var dc = CreateDC("DISPLAY", display, null, 0);
            if (dc == 0) return default;
            try { return f(dc); }
            finally { DeleteDC(dc); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MonitorInfoEx
        {
            public uint Size;
            public int Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        }

        [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(nint monitor, ref MonitorInfoEx info);
        [DllImport("user32.dll")] static extern nint SetThreadDpiAwarenessContext(nint context);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateDCW")] static extern nint CreateDC(string driver, string device, string? output, nint init);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
        [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(nint dc, [Out] ushort[] ramp);
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(nint dc, [In] ushort[] ramp);
    }
}
