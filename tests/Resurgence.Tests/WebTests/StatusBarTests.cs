using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Ui;
using Resurgence.Ui.Shell;

namespace Resurgence.Tests.WebTests;

public sealed class StatusBarTests : UiContext
{
    [Fact]
    public void TheLauncherLabelIsNeverTranslated()
    {
        Services.GetRequiredService<HostMode>().Launcher = true;
        var ui = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new("fr");
            var cut = Render<StatusBar>(p => p.Add(b => b.Minimal, true));
            Assert.Equal("Launcher", cut.Find(".launcher-label").TextContent);
        }
        finally { CultureInfo.CurrentUICulture = ui; }
    }

    // the words are only clipped on narrow windows: a screen reader reads "ammo: 150d", with the language's own colon, and one tooltip shows
    [Theory]
    [InlineData("en", "ammo: 150d", "fuel: 0d")]
    [InlineData("fr", "munitions\u00a0: 150\u00a0j", "carburant\u00a0: 0\u00a0j")]
    public void AmmoAndFuelBadgesNameThemselvesInTheirLanguageWithOneTooltip(string lang, string ammo, string fuel)
    {
        var ui = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new(lang);
            var cut = Render<StatusBar>(p => p.Add(b => b.Session, new Resurgence.Services.Session("Fox", 5)));
            var badges = cut.FindAll(".service");
            Assert.Equal(2, badges.Count);
            Assert.Equal(ammo, badges[0].GetAttribute("aria-label"));
            Assert.Equal(fuel, badges[1].GetAttribute("aria-label"));
            Assert.All(badges, b => Assert.Null(b.GetAttribute("title")));
            Assert.All(badges, b => Assert.False(string.IsNullOrEmpty(b.GetAttribute("data-tip"))));
        }
        finally { CultureInfo.CurrentUICulture = ui; }
    }

    [Theory]
    [InlineData(false, 1, 3)]
    [InlineData(true, 1, 3)]
    public void OnTheLiveSiteTheWalletAndMessagesLinksAndTheFriendsAndBalancesStay(bool live, int links, int walletLinks)
    {
        Services.GetRequiredService<HostMode>().Live = live;
        var cut = Render<StatusBar>(p => p.Add(b => b.Session, new Resurgence.Services.Session("Fox", 5)));
        Assert.Equal(links, cut.FindAll("a[href='/messages']").Count);
        Assert.Single(cut.FindAll("button.friends"));
        Assert.Equal(walletLinks, cut.FindAll("a[href^='/wallet']").Count);
        Assert.Single(cut.FindAll(".pill.ems"));
    }

    // a signed-out visitor has no wallet: no em$ or gm$ balance, neither "?" nor 0
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASignedOutBarShowsNoBalance(bool live)
    {
        Services.GetRequiredService<HostMode>().Live = live;
        var cut = Render<StatusBar>();
        Assert.Empty(cut.FindAll("a[href='/wallet/ems'], a[href='/wallet/gms'], .pill.ems"));
    }

    // a purchase's dialog closes after it: the bar shows the new balance at once, not at the next poll
    [Fact]
    public void TheBalancesAreReadAgainWhenADialogCloses()
    {
        var cut = Render<StatusBar>(p => p.Add(b => b.Session, new Resurgence.Services.Session("Fox", 5)));
        var state = Services.GetRequiredService<Resurgence.Services.Mocks.MockWalletState>();
        Assert.Equal($"{state.Ems}", cut.Find(".pill.ems").TextContent);

        state.Ems -= 30;
        Services.GetRequiredService<Resurgence.Ui.Modals.ModalService>().Close();

        cut.WaitForAssertion(() => Assert.Equal($"{state.Ems}", cut.Find(".pill.ems").TextContent));
    }
}
