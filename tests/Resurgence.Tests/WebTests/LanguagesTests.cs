using Resurgence.Ui;

namespace Resurgence.Tests.WebTests;

public class LanguagesTests
{
    [Theory]
    [InlineData("de-AT", "de")]
    [InlineData("pt", "pt-BR")]
    [InlineData("pt-PT", "pt-PT")]
    [InlineData("no", "nb")]
    [InlineData("nn", "nb")]
    [InlineData("nb-NO", "nb")]
    [InlineData("EN", "en")]
    [InlineData("zz", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void MatchPicksTheLanguageOfATag(string? tag, string? code) => Assert.Equal(code, Languages.Match(tag)?.Code);

    [Fact]
    public void FindIgnoresCase() => Assert.Equal("fr", Languages.Find("FR")?.Code);

    [Fact]
    public void EveryLanguageHasItsFlagFile() =>
        Assert.All(Languages.Host, l => Assert.True(File.Exists(Repo.Path("src", "Ui", "wwwroot", "flags", l.Flag + ".svg")), l.Code));

    [Fact]
    public void TheHostListHoldsTheInterfaceLanguagesAndTheInterfaceListIsUnchanged()
    {
        Assert.Equal(19, Languages.All.Length);
        Assert.All(Languages.All, l => Assert.Contains(l.Code, Languages.Host.Select(h => h.Code)));
        Assert.Equal(Languages.Host.Length, Languages.Host.Select(l => l.Code).Distinct().Count());
        Assert.Equal(Languages.Host.Length, Languages.Host.Select(l => l.Name).Distinct().Count());
        Assert.Equal(("Español (España)", "es"), (Languages.FindHost("es")!.Name, Languages.FindHost("es")!.Flag));
        Assert.Equal(("Español (Latinoamérica)", "latam"), (Languages.FindHost("es-419")!.Name, Languages.FindHost("es-419")!.Flag));
        Assert.Equal("gb", Languages.FindHost("en-GB")!.Flag);
        Assert.Equal("en", Languages.Find("en")!.Flag);
        Assert.Null(Languages.Find("es-419"));
        Assert.Null(Languages.FindHost("xx"));
    }

    [Theory]
    [InlineData("es-419", "es", true)]
    [InlineData("es", "es", true)]
    [InlineData("en-GB", "en", true)]
    [InlineData("en", "en", true)]
    [InlineData("ES-419", "es", true)]
    [InlineData("fr", "es", false)]
    [InlineData("uk", "en", false)]
    [InlineData("", "en", false)]
    [InlineData(null, "en", false)]
    public void TheFilterMatchesThePrimaryLanguage(string? game, string current, bool same) => Assert.Equal(same, Languages.SamePrimary(game, current));

    // #1371: the server accepts the host languages (`Games.HostLanguages`); the server project is not visible here, so its source is read
    [Fact]
    public void TheServersHostLanguagesAreTheHostList()
    {
        var source = File.ReadAllText(Repo.Path("server", "Server", "Multiplayer.cs"));
        string[] Codes(string name)
        {
            var list = System.Text.RegularExpressions.Regex.Match(source, @"public static readonly string\[\] " + name + @" =\s*\[(.*?)\];", System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
            return [.. System.Text.RegularExpressions.Regex.Matches(list, "\"([^\"]+)\"").Select(m => m.Groups[1].Value)];
        }
        // #930: its mission-text languages (`Games.Languages`) stay the launcher's
        Assert.Equal(Languages.All.Select(l => l.Code).Order(StringComparer.Ordinal), Codes("Languages").Order(StringComparer.Ordinal));
        Assert.Equal(Languages.Host.Select(l => l.Code).Order(StringComparer.Ordinal), Codes("Languages").Concat(Codes("HostLanguages")).Order(StringComparer.Ordinal));
    }
}
