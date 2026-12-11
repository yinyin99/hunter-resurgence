using Microsoft.Win32;
using Resurgence.Launcher;
using Resurgence.Services;
using static Resurgence.Tests.LauncherApp.Files;

namespace Resurgence.Tests.LauncherApp;

/// <summary>#1509: the game's exe is marked DPI-aware before a Borderless or Windowed start, on temporary keys instead of HKCU and HKLM.</summary>
public class DpiCompatTests
{
    const string Exe = @"C:\Games\client\client.exe";
    const string Layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

    static void WithRoots(Action<RegistryKey, RegistryKey> test)
    {
        var id = Guid.NewGuid().ToString("N");
        var (u, m) = (@"Software\resurgence-test-u-" + id, @"Software\resurgence-test-m-" + id);
        using var user = Registry.CurrentUser.CreateSubKey(u);
        using var machine = Registry.CurrentUser.CreateSubKey(m);
        try { test(user, machine); }
        finally { Registry.CurrentUser.DeleteSubKeyTree(u, false); Registry.CurrentUser.DeleteSubKeyTree(m, false); }
    }

    static void Seed(RegistryKey root, string? flags) { if (flags is not null) root.CreateSubKey(Layers).SetValue(Exe, flags); }

    static object? Flags(RegistryKey root) => root.OpenSubKey(Layers)?.GetValue(Exe);

    [Theory]
    [InlineData(null, "~ HIGHDPIAWARE")]
    [InlineData("~ RUNASADMIN", "~ RUNASADMIN HIGHDPIAWARE")]
    [InlineData("WIN7RTM", "WIN7RTM HIGHDPIAWARE")] // the player's text stays as it is
    [InlineData("~ PERPROCESSSYSTEMDPIFORCEOFF", "~ PERPROCESSSYSTEMDPIFORCEOFF HIGHDPIAWARE")]
    [InlineData("~ DPIUNAWARE", "~ DPIUNAWARE")]
    [InlineData("~ RUNASADMIN gdidpiscaling DPIUNAWARE", "~ RUNASADMIN gdidpiscaling DPIUNAWARE")]
    [InlineData("~ HIGHDPIAWARE", "~ HIGHDPIAWARE")]
    public void TheFlagIsAppendedAndAnExistingScalingChoiceStays(string? before, string after) => WithRoots((user, machine) =>
    {
        Seed(user, before);
        Assert.Null(DpiCompat.Set(user, machine, Exe));
        Assert.Equal(after, Flags(user));
    });

    [Fact]
    public void AScalingChoiceInTheMachineKeyIsLeftAloneAndNothingIsWrittenThere() => WithRoots((user, machine) =>
    {
        Seed(machine, "~ GDIDPISCALING");
        Assert.Null(DpiCompat.Set(user, machine, Exe));
        Assert.Null(Flags(user));
        Assert.Equal("~ GDIDPISCALING", Flags(machine));

        Seed(machine, "~ RUNASADMIN"); // another flag there does not count
        Assert.Null(DpiCompat.Set(user, machine, Exe));
        Assert.Equal("~ HIGHDPIAWARE", Flags(user));
        Assert.Equal("~ RUNASADMIN", Flags(machine));
    });

    [Fact]
    public void OtherExesKeepTheirFlags() => WithRoots((user, machine) =>
    {
        user.CreateSubKey(Layers).SetValue(@"C:\other.exe", "~ RUNASADMIN");
        DpiCompat.Set(user, machine, Exe);
        Assert.Equal("~ RUNASADMIN", user.OpenSubKey(Layers)!.GetValue(@"C:\other.exe"));
    });

    [Theory]
    [InlineData(DisplayMode.Borderless, true)]
    [InlineData(DisplayMode.Windowed, true)]
    [InlineData(DisplayMode.Fullscreen, false)]
    public void OnlyBorderlessAndWindowedStartsSetTheFlag(DisplayMode mode, bool set) => WithRoots((user, machine) =>
    {
        using var temp = new TempDir("resurgence-test-");
        Write(Path.Combine(temp.Path, "g.cfg"), "129\n0\n1920 1080 60\n2\n0\n0\n0\n0\n0\n");
        var svc = new GameSettingsService(new("1", "no-such-client.exe", "g.cfg", "o.bin"), new Prefs { DisplayMode = mode }, temp.Path, () => { }, monitor: () => (2560, 1440, 144), clientExe: () => Exe, compat: user, machineCompat: machine);
        svc.PrepareStart(true);
        Assert.Equal(set ? "~ HIGHDPIAWARE" : null, Flags(user));
    });

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("~ HIGHDPIAWARE", null, true)]
    [InlineData("~ RUNASADMIN HIGHDPIAWARE", null, true)]
    [InlineData(null, "~ HIGHDPIAWARE", true)]
    [InlineData("~ DPIUNAWARE", null, false)]
    [InlineData("~ GDIDPISCALING", null, false)]
    [InlineData("~ HIGHDPIAWARE", "~ DPIUNAWARE", false)]
    [InlineData("~ RUNASADMIN", null, false)]
    public void TheGameIsAwareOnlyWithTheFlagAndNoUnawareChoice(string? userFlags, string? machineFlags, bool aware) => WithRoots((user, machine) =>
    {
        Seed(user, userFlags);
        Seed(machine, machineFlags);
        Assert.Equal(aware, DpiCompat.Aware(user, machine, Exe));
    });

    [Fact]
    public void AfterTheStartsOwnWriteTheGameIsAwareUnlessThePlayerChoseUnaware() => WithRoots((user, machine) =>
    {
        Assert.Null(DpiCompat.Set(user, machine, Exe));
        Assert.True(DpiCompat.Aware(user, machine, Exe));
        user.DeleteSubKeyTree(Layers);
        Seed(user, "~ DPIUNAWARE");
        Assert.Null(DpiCompat.Set(user, machine, Exe)); // left alone
        Assert.False(DpiCompat.Aware(user, machine, Exe));
    });
}
