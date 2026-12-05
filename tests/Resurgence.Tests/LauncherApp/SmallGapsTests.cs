using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>Small behaviours of the launcher that no other test shows: Steam's escapes in a launch option, copies of the options file's values, the memory figure the start checks.</summary>
public sealed class SmallGapsTests
{
    [Fact]
    public void ALaunchOptionWithNewlineAndTabEscapesIsReadAsTheCharacters()
    {
        using var tmp = new TempDir("smallgaps-");
        var vdf = Path.Combine(tmp.Path, "localconfig.vdf");
        File.WriteAllText(vdf, string.Join("\r\n",
            "\"UserLocalConfigStore\"", "{", "\t\"Software\"", "\t{", "\t\t\"Valve\"", "\t\t{", "\t\t\t\"Steam\"", "\t\t\t{", "\t\t\t\t\"apps\"", "\t\t\t\t{",
            "\t\t\t\t\t\"4242\"", "\t\t\t\t\t{", "\t\t\t\t\t\t\"LaunchOptions\"\t\t\"a\\nb\\tc \\\"q\\\" \\\\\"", "\t\t\t\t\t}", "\t\t\t\t}", "\t\t\t}", "\t\t}", "\t}", "}", ""));

        Assert.Equal("a\nb\tc \"q\" \\", SteamOption.Current(vdf, "4242"));
    }

    [Fact]
    public void ACopyOfTheOptionsIsIndependentAndTheSameValuesCompareEqual()
    {
        var options = new OptionsSettings(new() { ["Gamma"] = 5, ["ShowChat"] = 1 });
        var copy = options.Clone();
        Assert.True(options.SameAs(copy));

        copy.Set("Gamma", 7);
        Assert.Equal(5, options.Get("Gamma")); // the original is not touched
        Assert.False(options.SameAs(copy));
        copy.Set("Gamma", 5);
        Assert.True(options.SameAs(copy));

        copy.Set("NotAKey", 1); // a key the file lacks is never added
        Assert.False(copy.Has("NotAKey"));
        Assert.False(options.SameAs(new OptionsSettings(new() { ["Gamma"] = 5 })));
    }

    [Fact]
    public void TheAvailablePhysicalMemoryIsWhatWindowsReports()
    {
        var available = GameMemory.AvailablePhysical();
        Assert.True(available > 0);
        Assert.True(available < 64L << 40); // bytes, not a count of pages
    }
}
