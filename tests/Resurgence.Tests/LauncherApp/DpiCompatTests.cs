using Microsoft.Win32;
using Resurgence.Launcher;
using Resurgence.Services;
using static Resurgence.Tests.LauncherApp.Files;

namespace Resurgence.Tests.LauncherApp;

/// <summary>#1509: the game's exe is marked DPI-aware before a Borderless or Windowed start, on a temporary key instead of HKCU.</summary>
public class DpiCompatTests
{
    const string Exe = @"C:\Games\client\client.exe";
    const string Layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

    static void WithRoot(Action<RegistryKey> test)
    {
        var name = @"Software\resurgence-test-" + Guid.NewGuid().ToString("N");
        using var root = Registry.CurrentUser.CreateSubKey(name);
        try { test(root); }
        finally { Registry.CurrentUser.DeleteSubKeyTree(name, false); }
    }

    static void Seed(RegistryKey root, string? flags) { if (flags is not null) root.CreateSubKey(Layers).SetValue(Exe, flags); }

    static object? Flags(RegistryKey root) => root.OpenSubKey(Layers)?.GetValue(Exe);

    [Theory]
    [InlineData(null, "~ HIGHDPIAWARE")]
    [InlineData("~ RUNASADMIN", "~ RUNASADMIN HIGHDPIAWARE")]
    [InlineData("WIN7RTM", "~ WIN7RTM HIGHDPIAWARE")]
    [InlineData("~ DPIUNAWARE", "~ DPIUNAWARE")]
    [InlineData("~ RUNASADMIN GDIDPISCALING DPIUNAWARE", "~ RUNASADMIN GDIDPISCALING DPIUNAWARE")]
    [InlineData("~ HIGHDPIAWARE", "~ HIGHDPIAWARE")]
    [InlineData("~ PERPROCESSSYSTEMDPIFORCEOFF", "~ PERPROCESSSYSTEMDPIFORCEOFF")]
    public void TheFlagIsMergedAndAnExistingDpiChoiceStays(string? before, string after) => WithRoot(root =>
    {
        Seed(root, before);
        DpiCompat.Set(root, Exe);
        Assert.Equal(after, Flags(root));
    });

    [Fact]
    public void OtherExesKeepTheirFlags() => WithRoot(root =>
    {
        root.CreateSubKey(Layers).SetValue(@"C:\other.exe", "~ RUNASADMIN");
        DpiCompat.Set(root, Exe);
        Assert.Equal("~ RUNASADMIN", root.OpenSubKey(Layers)!.GetValue(@"C:\other.exe"));
    });

    [Theory]
    [InlineData(DisplayMode.Borderless, true)]
    [InlineData(DisplayMode.Windowed, true)]
    [InlineData(DisplayMode.Fullscreen, false)]
    public void OnlyBorderlessAndWindowedStartsSetTheFlag(DisplayMode mode, bool set) => WithRoot(root =>
    {
        using var temp = new TempDir("resurgence-test-");
        Write(Path.Combine(temp.Path, "g.cfg"), "129\n0\n1920 1080 60\n2\n0\n0\n0\n0\n0\n");
        var svc = new GameSettingsService(new("1", "no-such-client.exe", "g.cfg", "o.bin", "fake_"), new Prefs { DisplayMode = mode }, temp.Path, () => { }, monitor: () => (2560, 1440, 144), clientExe: () => Exe, compat: root);
        svc.PrepareStart(true);
        Assert.Equal(set ? "~ HIGHDPIAWARE" : null, Flags(root));
    });
}
