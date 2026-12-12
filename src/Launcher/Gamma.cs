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

/// <summary>The ramp the display had before the launcher changed it, as base64 of its 1536 bytes, kept in launcher.json (<see cref="Prefs.GammaOriginal"/>) while a ramp is applied.</summary>
public sealed record GammaSaved(string Display, string Ramp);

/// <summary>
/// #1710: the game applies its Gamma slider only as a Direct3D 9 gamma ramp, which Windows ignores for a window; so while a Borderless or Windowed game runs and is in front, the launcher sets the same ramp
/// on the display the game's window is on (GDI <c>SetDeviceGammaRamp</c>) and puts the display's own ramp back when the game is not in front, has ended, or the launcher closes. The ramp the display had is kept in launcher.json
/// while the new one is applied, so a launcher that was killed (nothing runs its restore) is undone by the next one (<see cref="Restore"/> at its start) and never mistaken for the original. Fullscreen (Exclusive) is the game's own: nothing is done there (<see cref="Applies"/>).
/// ponytail: a display change by another program while the game is in front (f.lux, a colour profile) is overwritten every second and, at the end, so is its ramp by the one saved at the start.
/// </summary>
public sealed class Gamma(IDisplayRamp ramps, Prefs prefs, Action save, ILogger? log = null)
{
    /// <summary>The slider value that is no correction (gamma 1.0): the display is left alone, so a colour profile survives a game that has the slider in the middle.</summary>
    const int Neutral = 50;
    const int RampBytes = 3 * 256 * 2;

    /// <summary>The key of the game's options file: <c>&lt;value name="&lt;Product&gt;_Gamma" type="int"&gt;0 to 100&lt;/value&gt;</c>.</summary>
    static readonly Regex Key = new("""<value name="[^"]*_Gamma" type="int">(\d+)</value>""");

    readonly object gate = new();
    ushort[]? wanted, readBack; // the ramp last set, and what the display read back after it
    bool warned;

    /// <summary>Only Borderless and Windowed games: the game runs windowed there. Fullscreen (Exclusive) and an unknown mode (no choice yet) are left alone.</summary>
    public static bool Applies(DisplayMode? mode) => mode is DisplayMode.Borderless or DisplayMode.Windowed;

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

    /// <summary>
    /// One look at the game: <paramref name="window"/> is its window (0 for none), <paramref name="foreground"/> whether it is in front (null: unknown, as at a lock screen: nothing changes), <paramref name="value"/> the slider value
    /// (null: unknown). The ramp is applied while the window is in front on its display and the value is not <see cref="Neutral"/>, and is restored otherwise or when the window moved to another display.
    /// </summary>
    public void Tick(nint window, bool? foreground, int? value)
    {
        if (foreground is null) return;
        lock (gate)
        {
            var display = foreground == true && window != 0 && value is not (null or Neutral) ? ramps.Display(window) : null;
            if (prefs.GammaOriginal is { } on && on.Display != display) RestoreSaved(on);
            if (display is null) return;
            var want = Ramp(value!.Value);
            if (prefs.GammaOriginal is null)
            {
                if (ramps.Get(display) is not { } original) return;
                prefs.GammaOriginal = new(display, Convert.ToBase64String(MemoryMarshal.AsBytes(original.AsSpan())));
                save();
            }
            // the ramp is set again when the slider moved or something reset the display's ramp (a driver, a display change)
            if (want.AsSpan().SequenceEqual(wanted) && ramps.Get(display) is { } now && now.AsSpan().SequenceEqual(readBack)) return;
            if (ramps.Set(display, want)) { wanted = want; readBack = ramps.Get(display); }
            else if (!warned) { warned = true; log?.LogWarning("Windows did not accept the game's gamma ramp for {Display}; the screen stays as it is", display); }
        }
    }

    /// <summary>Puts the display's own ramp back, if one was applied (the game ended or is not in front, the launcher closes) or a launcher left one (its start). Nothing to restore: nothing is done.</summary>
    public void Restore()
    {
        lock (gate)
            if (prefs.GammaOriginal is { } on) RestoreSaved(on);
    }

    void RestoreSaved(GammaSaved on)
    {
        var bytes = new byte[RampBytes];
        if (!Convert.TryFromBase64String(on.Ramp, bytes, out var n) || n != RampBytes) log?.LogWarning("The saved gamma ramp of {Display} is damaged and dropped", on.Display);
        else if (!ramps.Set(on.Display, MemoryMarshal.Cast<byte, ushort>(bytes.AsSpan()).ToArray())) log?.LogWarning("The gamma ramp of {Display} could not be put back", on.Display);
        prefs.GammaOriginal = null;
        wanted = readBack = null;
        save();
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
                gamma.Tick(w, w == 0 ? false : windows.Foreground(w, out _), v);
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
