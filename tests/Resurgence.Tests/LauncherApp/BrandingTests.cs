using Resurgence.Ui;
using System.Globalization;

namespace Resurgence.Tests.LauncherApp;

/// <summary>Links: read from settings.json values, none without them, placeholders ignored, the variables win when set. The localizer's argument and markup holes.</summary>
public class BrandingTests
{
    [Fact]
    public void LinksAreReadFromTheSettingsAndPlaceholdersAndMissingKeysGiveNone()
    {
        var b = new Resurgence.Ui.Branding(new() { ["link_support"] = "https://example.test/n", ["link_forum"] = "<forum>" });
        Assert.True(b.Link("support") == "https://example.test/n" && b.Link("forum") is null && b.Link("wiki") is null, "links: configured, placeholder and missing");
    }

    [Fact]
    public void VariableWinsOnlyWhenSet()
    {
        var b = new Resurgence.Ui.Branding(new() { ["link_source"] = "https://example.test/repo", ["link_backup"] = "https://example.test/old" });
        var set = b.With("link_backup", "https://example.test/new").With("link_discord", "https://example.test/d");
        Assert.True(set.Link("backup") == "https://example.test/new" && set.Link("source") == "https://example.test/repo" && set.Link("discord") == "https://example.test/d", "the variables win, other keys kept");
        Assert.True(b.With("link_backup", "").Link("backup") == "https://example.test/old" && b.With("link_source", null).Link("source") == "https://example.test/repo", "unset keeps settings.json");
    }

    static void English(Action a)
    {
        var old = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        try { a(); }
        finally { CultureInfo.CurrentUICulture = old; }
    }

    [Fact]
    public void ATextWithArgumentsFormatsAndAMissingKeyIsReported() => English(() =>
    {
        var loc = Resurgence.Tests.WebTests.TestLoc.Make();
        Assert.Equal("Congratulations Rex, your brand new Hunter Resurgence account has been created!", loc["Welcome.Congrats", "Rex"].Value);
        Assert.True(loc["No.Such.Key", 1].ResourceNotFound);
    });

    [Fact]
    public void HtmlEncodesTheTextAndKeepsTheGivenTags() => English(() =>
    {
        var loc = Resurgence.Tests.WebTests.TestLoc.Make();
        Assert.Equal("Game info &amp; Starting point", loc.Html("Launch.Info").Value);
        var tutorials = loc.Html("Help.Tut.Intro", "<a href=\"/t\">", "</a>").Value;
        Assert.Contains("Learn the basics of how to play the game.", tutorials);
        Assert.Contains("<a href=\"/t\">playable tutorials</a>", tutorials);
        Assert.Contains("&#39;", loc.Html("Bank.A1").Value);
    });

    [Fact]
    public void FragRendersStringHolesAsTextAndFragmentsAsMarkup() => English(() =>
    {
        using var ctx = new Bunit.BunitContext();
        var loc = Resurgence.Tests.WebTests.TestLoc.Make();
        Microsoft.AspNetCore.Components.RenderFragment support = b => b.AddMarkupContent(0, "<b>support</b>");
        var html = ctx.Render(loc.Frag("Done.TechText", "<i>guide</i>", support)).Markup;
        Assert.Contains("Head on over to the &lt;i&gt;guide&lt;/i&gt;,", html);
        Assert.Contains("send a message to our <b>support</b>.", html);
    });
}
