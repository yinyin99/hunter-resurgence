using Microsoft.Win32;

namespace Resurgence.Launcher;

/// <summary>
/// Windows stretches a window of a program that does not declare DPI awareness (the game) when display scaling is above 100%, so a windowed picture is blurry and the pointer lands off. The per-user compatibility flag
/// <c>HIGHDPIAWARE</c> (Properties, Compatibility, "Override high DPI scaling behaviour: Application") turns that off for one exe. Written below HKCU: no admin, and it holds when Steam starts the game.
/// </summary>
static class DpiCompat
{
    const string Path = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

    /// <summary>
    /// Adds <c>HIGHDPIAWARE</c> to the flags of <paramref name="exe"/>, keeping the others; an existing DPI choice (<c>DPIUNAWARE</c>, <c>GDIDPISCALING</c>, <c>HIGHDPIAWARE</c>, the <c>PERPROCESSSYSTEMDPI</c> pair: every flag with DPI in its name) is left alone.
    /// A key that cannot be written is skipped: the picture stays as it was.
    /// </summary>
    /// <param name="root">HKCU in the launcher; a temporary key in the tests.</param>
    public static void Set(RegistryKey root, string exe)
    {
        try
        {
            using var k = root.CreateSubKey(Path);
            var flags = (k.GetValue(exe) as string ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(f => f != "~").ToList();
            if (flags.Any(f => f.Contains("DPI", StringComparison.OrdinalIgnoreCase))) return;
            k.SetValue(exe, "~ " + string.Join(' ', flags.Append("HIGHDPIAWARE")));
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
    }
}
