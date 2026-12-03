using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Ui;
using Resurgence.Ui.Pages;

namespace Resurgence.Tests.WebTests;

public sealed class HelpSupportTests : UiContext
{
    IReadOnlyList<string> WikiLinks(Dictionary<string, string> links)
    {
        Services.AddSingleton(new Branding(links));
        return Render<Help>().FindAll("ul.ways a").Select(a => a.GetAttribute("href")!).Where(h => h.Contains("wiki")).ToList();
    }

    [Fact]
    public void OnlyTheWikiDestinationsThatAreSetAreOffered()
    {
        Assert.Equal(["https://wiki.test/en", "https://wiki.test/fr"], WikiLinks(new() { ["link_wiki"] = "https://wiki.test/en", ["link_wiki_fr"] = "https://wiki.test/fr" }));
        var text = Render<Help>().Find("ul.ways").TextContent;
        Assert.Contains("French", text);
        Assert.DoesNotContain("German", text);
        Assert.DoesNotContain("Spanish", text);
    }

    [Fact]
    public void WithoutAWikiSettingTheRowIsNotShown()
    {
        Assert.Empty(WikiLinks(new()));
        Assert.DoesNotContain("wiki", Render<Help>().Find("ul.ways").TextContent, StringComparison.OrdinalIgnoreCase);
    }
}
