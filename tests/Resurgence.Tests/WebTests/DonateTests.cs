using System.Text.RegularExpressions;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui;
using Resurgence.Ui.Pages;
using Resurgence.Ui.Shell;

namespace Resurgence.Tests.WebTests;

/// <summary>The Donate page and its menu entry (docs/website.md#donate).</summary>
public sealed class DonateTests : UiContext
{
    // addresses built here, not typed, so no line of the test looks like a real one
    static readonly string Btc = "bc1q" + new string('b', 30), Eth = "E" + new string('t', 40), Sol = new string('S', 43), Ltc = "ltc1q" + new string('l', 35);

    sealed class Fake(Donation? donation) : IDonateService
    {
        public Task<Donation?> GetAsync() => Task.FromResult(donation);
    }

    static Donation Open(params DonateWay[] ways) => new Donation(12, 12 * 3600, ways);

    /// <summary>The thread's interface language for a test (this PC is French): the texts and the plural forms follow it.</summary>
    sealed class CultureScope : IDisposable
    {
        readonly System.Globalization.CultureInfo old = System.Globalization.CultureInfo.CurrentUICulture;
        public CultureScope(string code) => System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(code);
        public void Dispose() => System.Globalization.CultureInfo.CurrentUICulture = old;
    }

    string T(string key) => Services.GetRequiredService<IStringLocalizer<Strings>>()[key].Value;

    IRenderedComponent<Donate> Page(Donation? donation)
    {
        Services.AddSingleton<IDonateService>(new Fake(donation));
        return Render<Donate>();
    }

    string Landed() => "/" + Services.GetRequiredService<NavigationManager>().ToBaseRelativePath(Services.GetRequiredService<NavigationManager>().Uri);

    [Fact]
    public void TheNoticeIsTheFirstThingInBoldAsThreeSeparateStringsBeforeAnyChoiceAddressOrButton()
    {
        var cut = Page(Open(new("btc", Btc), new("kofi", "https://ko-fi.test/a")));

        var page = cut.Find(".donate");
        var notice = page.Children[1];  // the first thing under the title
        Assert.Equal(("H2", "note"), (page.Children[0].TagName, notice.GetAttribute("role")));
        Assert.Equal([T("Donate.Notice1"), T("Donate.Notice2"), T("Donate.Notice3")], notice.QuerySelectorAll("p > strong").Select(s => s.TextContent));
        Assert.Equal(3, notice.QuerySelectorAll("p").Length);
        Assert.Equal("donate-way", page.Children[2].Id);  // then the choice of the way
        cut.Find(".way").Click();
        Assert.True(cut.Markup.IndexOf("donate-btc", StringComparison.Ordinal) > cut.Markup.IndexOf(T("Donate.Notice3"), StringComparison.Ordinal));
    }

    [Fact]
    public void WithTwoWaysSetThePageAsksFirstAndShowsNothingUntilTheChoice()
    {
        var cut = Page(Open(new("btc", Btc), new("kofi", "https://ko-fi.test/a")));

        // two equal options, the crypto one first; no address, QR code or Ko-fi button yet
        Assert.Equal([T("Donate.Crypto") + T("Donate.CryptoHint"), "Ko-fi" + T("Donate.KofiPay") + T("Donate.KofiHint")], cut.FindAll(".ways .way").Select(w => w.TextContent));
        Assert.Equal(["false", "false"], cut.FindAll(".way").Select(w => w.GetAttribute("aria-pressed")));
        Assert.Empty(cut.FindAll(".panel, .qr, .address, a.btn"));

        cut.FindAll(".way")[1].Click();  // Ko-fi: its line and its button, no coin
        Assert.Equal(["false", "true"], cut.FindAll(".way").Select(w => w.GetAttribute("aria-pressed")));
        Assert.Equal(T("Donate.KofiText"), cut.Find(".panel.kofi .kofi-row p").TextContent);
        Assert.Equal("https://ko-fi.test/a", cut.Find(".panel.kofi a.btn").GetAttribute("href"));
        Assert.Empty(cut.FindAll(".qr, .address, .choice"));

        cut.FindAll(".way")[0].Click();  // crypto: the coins, no Ko-fi button
        Assert.NotEmpty(cut.FindAll(".choice .seg"));
        Assert.Empty(cut.FindAll("a.btn, .panel.kofi"));
    }

    // the operator's Ko-fi takes PayPal and cards: a fixed line under the Ko-fi title, in the first choice and in the Ko-fi view, and only where Ko-fi is offered
    [Fact]
    public void TheKofiOptionAndViewSayPayWithPayPalOrACardAndTheCoinsDoNot()
    {
        using var _ = new CultureScope("en");
        var cut = Page(Open(new("btc", Btc), new("kofi", "https://ko-fi.test/a")));

        var kofiWay = cut.FindAll(".way")[1];
        Assert.Equal("Pay with PayPal, a card, Apple Pay or Google Pay", kofiWay.QuerySelector(".name + .pay")!.TextContent);  // right under the title
        Assert.Empty(cut.FindAll(".way")[0].QuerySelectorAll(".pay"));
        kofiWay.Click();
        Assert.Equal("Pay with PayPal, a card, Apple Pay or Google Pay", cut.Find(".panel.kofi > .pay").TextContent);
        Assert.Empty(cut.FindAll("img, svg.logo"));  // no logo files: text only
    }

    [Fact]
    public void OneWaySetIsShownDirectlyWithoutTheChoice()
    {
        var crypto = Page(Open(new DonateWay("btc", Btc)));
        Assert.Empty(crypto.FindAll(".ways"));
        Assert.Equal("donate-btc", Assert.Single(crypto.FindAll("div.coin")).Id);
        Assert.Empty(crypto.FindAll("a.btn"));
        Assert.DoesNotContain("PayPal", crypto.Markup);  // no Ko-fi set: no payment line
    }

    [Fact]
    public void OnlyKofiSetIsShownDirectlyToo()
    {
        var cut = Page(Open(new DonateWay("kofi", "https://ko-fi.test/a")));

        Assert.Empty(cut.FindAll(".ways, .choice, .qr"));
        Assert.Equal("https://ko-fi.test/a", cut.Find(".panel.kofi a.btn").GetAttribute("href"));
        Assert.Equal(T("Donate.KofiPay"), cut.Find(".panel.kofi > .pay").TextContent);  // directly: the line is there without the choice too
    }

    [Fact]
    public void OnlyTheChosenCoinShowsItsNetworkTextCopyButtonAndAQrCodeOfThatAddressTheFirstSetOneUntilAClick()
    {
        var cut = Page(Open(new DonateWay("btc", Btc), new DonateWay("sol", Sol)));

        // the choice offers the coins that are set, in the page's order; the first is shown
        Assert.Equal(["Bitcoin (BTC)", "Solana (SOL)"], cut.FindAll(".choice button").Select(b => b.TextContent));
        Assert.Equal(["true", "false"], cut.FindAll(".choice button").Select(b => b.GetAttribute("aria-pressed")));
        var btc = Assert.Single(cut.FindAll("div.coin"));
        Assert.Equal("donate-btc", btc.Id);
        Assert.Contains("Bitcoin", btc.QuerySelector(".network")!.TextContent);
        Assert.Equal(Btc, btc.QuerySelector("code.address")!.TextContent);
        Assert.Equal(T("Referral.Copy"), btc.QuerySelector(".copy button")!.TextContent);
        Assert.Single(cut.FindAll(".qr svg"));  // one code on screen
        // the picture is the QR code of the address: the modules it draws are the ones QRCoder makes of that text
        Assert.Equal(Qr.Modules(Btc), Drawn(btc.QuerySelector(".qr svg path")!.GetAttribute("d")!));

        cut.FindAll(".choice button")[1].Click();

        var sol = Assert.Single(cut.FindAll("div.coin"));
        Assert.Equal(("donate-sol", Sol), (sol.Id, sol.QuerySelector("code.address")!.TextContent));
        Assert.Single(cut.FindAll(".qr svg"));
        Assert.Equal(Qr.Modules(Sol), Drawn(sol.QuerySelector(".qr svg path")!.GetAttribute("d")!));
        Assert.NotEqual(Qr.Modules(Btc), Qr.Modules(Sol));
        Assert.Equal(["false", "true"], cut.FindAll(".choice button").Select(b => b.GetAttribute("aria-pressed")));
    }

    [Fact]
    public void AWayThatIsNotSetIsNotOffered()
    {
        var cut = Page(Open(new DonateWay("ltc", Ltc), new DonateWay("kofi", "https://ko-fi.test/a")));
        cut.FindAll(".way")[0].Click();

        Assert.Equal(["Litecoin (LTC)"], cut.FindAll(".choice button").Select(b => b.TextContent));
        Assert.Equal("donate-ltc", Assert.Single(cut.FindAll("div.coin")).Id);
    }

    [Fact]
    public void TheCopyButtonCopiesTheAddress()
    {
        var shell = JSInterop.SetupModule("./_content/Resurgence.Ui/shell.js");
        shell.SetupVoid("copy", _ => true).SetVoidResult();
        var cut = Page(Open(new DonateWay("eth", Eth)));

        cut.Find("#donate-eth .copy button").Click();

        Assert.Equal(Eth, Assert.Single(shell.Invocations["copy"]).Arguments.Single());
    }

    [Theory]
    [InlineData("https://ko-fi.test/a", true)]
    [InlineData("HTTPS://ko-fi.test/a", true)]  // the scheme in any case, as the server's setting check accepts it
    [InlineData("javascript:alert(1)", false)]  // a link opens only when it is a web address: without one the page has the coin alone
    public void TheKofiWayExistsOnlyForASecureLink(string link, bool offered)
    {
        var cut = Page(Open(new DonateWay("ltc", Ltc), new DonateWay("kofi", link)));

        Assert.Equal(offered, cut.FindAll(".ways").Count == 1);
        if (!offered) Assert.Empty(cut.FindAll("a.btn"));
    }

    [Theory]
    [InlineData("HTTPS://ko-fi.test/a", true)]
    [InlineData("http://ko-fi.test/a", false)]
    [InlineData("not a link", false)]
    public void KofiAloneOpensThePageAndItsEntryOnlyWithALinkThatOpens(string link, bool open)
    {
        var donation = Open(new DonateWay("kofi", link));
        Assert.Equal(open, donation.Open);

        var cut = Page(donation);
        Assert.Equal(open, cut.FindAll("a.btn").Count == 1);  // never an open page with nothing on it
        if (!open) Assert.Equal("/feed", Landed());
    }

    [Theory]
    [InlineData("HTTPS://ko-fi.test/a", true)]
    [InlineData("http://ko-fi.test/a", false)]
    public void TheMenuEntryForKofiAloneFollowsTheSameRule(string link, bool entry) =>
        Assert.Equal(entry, Items(Open(new DonateWay("kofi", link)), true).Contains("/donate"));

    [Theory]
    [InlineData(12 * 3600, 12, true)]
    [InlineData(100 * 3600, 0, false)]  // 0 is off for everyone: the feed
    public void OnlyThePlayerWhoPlayedTheThresholdSeesThePageElseTheHoursLeftOrTheFeed(long seconds, int minHours, bool shown)
    {
        var cut = Page(new(minHours, seconds, [new("btc", Btc)]));

        Assert.Equal(shown, cut.FindAll(".notice").Count == 1);
        if (!shown) Assert.Equal("/feed", Landed());
    }

    // below the threshold, with the page on, /donate stays and says what the menu entry says: no notice, no way to donate
    [Theory]
    [InlineData(11 * 3600 + 59 * 60, "Play 1 more hour on Resurgence to access")]
    [InlineData(0, "Play 12 more hours on Resurgence to access")]
    public void BelowTheThresholdThePageShowsTheHoursLeftInsteadOfTheWaysToDonate(long seconds, string text)
    {
        using var _ = new CultureScope("en");
        var cut = Page(new(12, seconds, [new("btc", Btc), new("kofi", "https://ko-fi.test/a")]));

        Assert.Equal(text, cut.Find("p.locked").TextContent);
        Assert.Equal(T("Donate.Title"), cut.Find("h2").TextContent);
        Assert.Empty(cut.FindAll(".notice, .way, .coin, a.btn"));
        Assert.Equal("/", Landed());  // no redirect
    }

    [Fact]
    public void SignedOutThePageIsTheFeed()
    {
        Services.AddSingleton<IDonateService>(sp => new MockDonateService(sp.GetRequiredService<ISessionService>()));
        Services.GetRequiredService<ISessionService>().SignOutAsync().GetAwaiter().GetResult();
        var cut = Render<Donate>();

        Assert.Empty(cut.FindAll(".donate"));
        Assert.Equal("/feed", Landed());
    }

    IRenderedComponent<MenuBar> Menu(Donation? donation, bool signedIn)
    {
        Services.AddSingleton<IDonateService>(new Fake(donation));
        return Render<MenuBar>(p => p.Add(m => m.SignedIn, signedIn));
    }

    List<string> Items(Donation? donation, bool signedIn) => Menu(donation, signedIn).FindAll("ul.items a").Select(a => a.GetAttribute("href")!).ToList();

    [Theory]
    [InlineData(12 * 3600, true, true)]
    [InlineData(11 * 3600 + 59 * 60, true, false)]  // below: greyed out, no link
    [InlineData(12 * 3600, false, false)]           // signed out: no entry whatever the service says
    public void TheMenuEntryIsRightOfRewardsAtTheThresholdForASignedInPlayer(long seconds, bool signedIn, bool link)
    {
        var items = Items(new(12, seconds, [new("btc", Btc)]), signedIn);

        Assert.Equal(link, items.Contains("/donate"));
        if (link) Assert.Equal(["/rewards", "/donate"], items.Skip(items.IndexOf("/rewards")));
        else Assert.Equal(signedIn ? "/rewards" : "/help", items[^1]);
    }

    [Theory]
    [InlineData(0, 1)]   // the threshold is off
    [InlineData(12, 0)]  // no way is set
    public void TheMenuHasNoEntryAtAllWhenTheThresholdIsOffOrNoWayIsSet(int minHours, int ways)
    {
        var cut = Menu(new(minHours, 100 * 3600, [.. Enumerable.Range(0, ways).Select(_ => new DonateWay("btc", Btc))]), true);

        Assert.DoesNotContain("/donate", cut.FindAll("ul.items a").Select(a => a.GetAttribute("href")));
        Assert.Empty(cut.FindAll("li.locked"));
    }

    [Fact]
    public void SignedOutThereIsNoGreyedEntryEither() => Assert.Empty(Menu(new(12, 0, [new("btc", Btc)]), false).FindAll("li.locked"));

    // below the threshold the entry is greyed out text, not a link, with the hours left (rounded up, at least 1, singular for 1) as its tooltip
    [Theory]
    [InlineData(11 * 3600 + 59 * 60, "Play 1 more hour on Resurgence to access")]  // 1 min left: 1, not 0
    [InlineData(11 * 3600, "Play 1 more hour on Resurgence to access")]
    [InlineData(10 * 3600 + 1, "Play 2 more hours on Resurgence to access")]       // 1 h 59 min 59 s left: 2
    [InlineData(0, "Play 12 more hours on Resurgence to access")]
    public void BelowTheThresholdTheEntryIsGreyedOutNotALinkAndSaysTheHoursLeft(long seconds, string text)
    {
        using var _ = new CultureScope("en");
        var cut = Menu(new(12, seconds, [new("btc", Btc)]), true);

        var entry = Assert.Single(cut.FindAll("ul.items li.locked"));
        Assert.Empty(entry.QuerySelectorAll("a"));
        var label = entry.QuerySelector(".item")!;
        Assert.Equal((T("Menu.Donate"), "true", "0"), (label.TextContent, label.GetAttribute("aria-disabled"), label.GetAttribute("tabindex")));  // focusable, so the keyboard shows the text too
        var tip = entry.QuerySelector("[role=tooltip]")!;
        Assert.Equal(text, tip.TextContent);
        Assert.Equal(tip.Id, label.GetAttribute("aria-describedby"));
        Assert.Equal("/rewards", entry.PreviousElementSibling!.QuerySelector("a")!.GetAttribute("href"));
    }

    // the plural form of the hours left in the languages that need more than "one" and "other" (CLDR, whole numbers)
    [Theory]
    [InlineData("en", 1, "One")]
    [InlineData("en", 2, "Other")]
    [InlineData("fr", 0, "One")]
    [InlineData("fr", 2, "Other")]
    [InlineData("cs", 3, "Few")]
    [InlineData("cs", 5, "Other")]
    [InlineData("pl", 1, "One")]
    [InlineData("pl", 22, "Few")]
    [InlineData("pl", 12, "Many")]
    [InlineData("pl", 5, "Many")]
    [InlineData("ru", 21, "One")]
    [InlineData("ru", 3, "Few")]
    [InlineData("ru", 11, "Many")]
    [InlineData("ru", 12, "Many")]
    [InlineData("ru", 25, "Many")]
    [InlineData("ro", 1, "One")]
    [InlineData("ro", 5, "Few")]
    [InlineData("ro", 19, "Few")]
    [InlineData("ro", 20, "Other")]
    [InlineData("ro", 100, "Other")]
    [InlineData("ro", 101, "Few")]
    [InlineData("ro", 119, "Few")]
    [InlineData("ro", 120, "Other")]
    [InlineData("ro", 121, "Other")]
    [InlineData("ru", 101, "One")]
    [InlineData("ru", 102, "Few")]
    [InlineData("pl", 112, "Many")]
    [InlineData("pl", 102, "Few")]
    [InlineData("cs", 2, "Few")]
    [InlineData("sl", 102, "Two")]
    [InlineData("sl", 103, "Few")]
    [InlineData("de", 2, "Other")]
    [InlineData("sl", 101, "One")]
    [InlineData("sl", 2, "Two")]
    [InlineData("sl", 4, "Few")]
    [InlineData("sl", 5, "Other")]
    public void ThePluralFormFollowsTheLanguage(string language, long n, string form) => Assert.Equal(form, Fmt.Plural(language, n));

    [Fact]
    public void EveryLanguageHasEveryPluralFormOfTheGreyedEntryText()
    {
        var l = Services.GetRequiredService<IStringLocalizer<Strings>>();
        foreach (var language in Languages.All)
        {
            using var _ = new CultureScope(language.Code);
            foreach (var n in Enumerable.Range(1, 120))
                Assert.Contains(n.ToString(), l.PlayMore(n));  // a form that is missing would give the key, which has no number
        }
    }

    // what the page draws: the dark runs of its path, row by row, as the modules of the code (the empty border is not drawn)
    static bool[][] Drawn(string path)
    {
        var runs = Regex.Matches(path, @"M(\d+) (\d+)h(\d+)v1h-\3z").Select(m => (X: int.Parse(m.Groups[1].Value) - Qr.Quiet, Y: int.Parse(m.Groups[2].Value) - Qr.Quiet, N: int.Parse(m.Groups[3].Value))).ToList();
        var size = Qr.Modules(Btc).Length;
        var grid = Enumerable.Range(0, size).Select(_ => new bool[size]).ToArray();
        foreach (var (x, y, n) in runs) for (var i = 0; i < n; i++) grid[y][x + i] = true;
        return grid;
    }
}
