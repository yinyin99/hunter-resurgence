using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui;
using Resurgence.Ui.Components;
using Resurgence.Ui.Pages;
using Resurgence.Ui.Pages.Browser;

namespace Resurgence.Tests.WebTests;

public sealed class SmallPagesTests : UiPageContext
{
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(8);

    [Fact]
    public void TheInviteButtonShowsTheLinkAndTheTablesListRewardsAndRecruits()
    {
        Services.AddSingleton(ServiceSpy<IAccountService>.Wrap(new MockAccountService(), out var spy));
        spy.Replace["RecruitingAsync"] = _ => Task.FromResult(new Recruiting("https://site.test/join/ABC",
            [new("1 purchase", [new("500 em$", null), new("A hat", 1227)], [new("One time", null)])],
            [new("Hunter02", new DateOnly(2026, 3, 9), "100 gm$")]));
        var cut = Render<InviteFriends>();

        Assert.Empty(cut.FindAll("p.link"));
        cut.Find("#invite").Click();
        Assert.Equal("https://site.test/join/ABC", cut.Find("p.link input").GetAttribute("value"));
        cut.Find("#invite").Click();
        Assert.Empty(cut.FindAll("p.link"));

        var reward = cut.Find("table.tbl:not(.recruits) tbody tr");
        Assert.Equal("1 purchase", reward.QuerySelector("td")!.TextContent);
        Assert.Equal("/store/item/1227", reward.QuerySelector("a")!.GetAttribute("href"));
        Assert.Equal(["500 em$", "A hat"], reward.QuerySelectorAll("td")[1].QuerySelectorAll("li").Select(li => li.TextContent));
        var recruit = cut.Find("table.recruits tbody tr");
        Assert.Equal(["Hunter02", "2026-03-09", "100 gm$"], recruit.QuerySelectorAll("td").Select(td => td.TextContent));
        Assert.Equal("/profile/Hunter02", recruit.QuerySelector("a")!.GetAttribute("href"));
    }

    [Fact]
    public void TheAgreementsPageNeedsBothTicksBeforeItContinuesToTheFeed()
    {
        var mock = new MockSessionService();
        mock.RequireLicense();
        Services.AddSingleton(ServiceSpy<ISessionService>.Wrap(mock, out var spy));
        var cut = Render<Eula>();
        var button = () => cut.Find("button.btn-primary");

        Assert.True(button().HasAttribute("disabled"));
        cut.FindAll("input.tick")[0].Change(true);
        Assert.True(button().HasAttribute("disabled"));
        cut.FindAll("input.tick")[1].Change(true);
        Assert.False(button().HasAttribute("disabled"));
        Assert.Equal(["/terms", "/your-data"], cut.FindAll("p a").Select(a => a.GetAttribute("href")!));

        button().Click();

        Assert.Contains("AcceptLicenseAsync()", spy.Calls);
        Assert.EndsWith("/feed", Nav.Uri);
    }

    [Fact]
    public async Task TheAgreementsPageIsNothingToConfirmWhenSignedOutOrAlreadyAccepted()
    {
        await Services.GetRequiredService<ISessionService>().SignOutAsync();
        Render<Eula>();
        Assert.EndsWith("/feed", Nav.Uri);
    }

    [Fact]
    public void TheAgreementsPageGoesBackToTheFeedForAnAccountThatAccepted()
    {
        Nav.NavigateTo("/eula");
        Render<Eula>(); // the mock account has accepted
        Assert.EndsWith("/feed", Nav.Uri);
    }

    [Fact]
    public void TheTermsPageListsTheTermsAndLinksYourData()
    {
        var cut = Render<TermsOfUse>();
        Assert.Equal(T("Terms.Title").ToUpperInvariant(), cut.Find("h2.page-title").TextContent);
        Assert.Equal(2, cut.FindAll("ul li").Count);
        Assert.Equal("/your-data", cut.Find("p a").GetAttribute("href"));
        Assert.Contains(T("Terms.Cheats"), cut.Markup);
    }

    [Fact]
    public void ACompletedSteamPaymentThanksAndNamesTheProduct()
    {
        var cut = Render<SteamCallback>(p => p.Add(c => c.Id, "ref-1"));
        Assert.Equal(T("Bank.SteamThanks"), cut.Find("h1").TextContent);
        Assert.Equal("Standard 500 em$", cut.Find("p strong").TextContent);
        Assert.Equal("/dashboard", cut.Find("a.btn").GetAttribute("href"));
    }

    [Fact]
    public void AFailedSteamPaymentSaysSoAndOffersTheBankAgain()
    {
        var cut = Render<SteamCallback>(p => p.Add(c => c.Id, "ref-fail"));
        Assert.Equal(T("Bank.SteamFailed"), cut.Find("h1").TextContent);
        Assert.Equal(T("Bank.SteamAborted"), cut.Find("p").TextContent);
        Assert.Equal("/bank/ems", cut.Find("a.btn").GetAttribute("href"));
    }

    [Fact]
    public void TheThankYouPageHandsTheCodeOfTheLinkToTheLauncher()
    {
        Services.AddSingleton(ServiceSpy<ISignupService>.Wrap(new MockSignupService(), out var spy));
        Nav.NavigateTo("/thank-you?code=abc123");
        var cut = Render<ThankYou>();
        Assert.Contains("SharedDataAsync(abc123)", spy.Calls);
        Assert.Contains(T("Browser.ThankYou"), cut.Markup);
    }

    [Fact]
    public void AnEmailLinkIsConfirmedWithItsKindAndCodeAndThenSaysDone()
    {
        Services.AddSingleton(ServiceSpy<ISignupService>.Wrap(new MockSignupService(), out var spy));
        Nav.NavigateTo("/email/change?code=abc&uuid=u1&src=s1");
        var cut = Render<EmailConfirm>();
        Assert.Contains(T("Browser.EmailProgress"), cut.Markup);

        cut.WaitForAssertion(() => Assert.Contains(T("Browser.EmailDone"), cut.Markup), Wait);
        Assert.Contains("ConfirmEmailAsync(change, abc, u1, s1)", spy.Calls);
    }

    [Fact]
    public async Task ARefusedEmailLinkLeavesTheNoticeInProgress()
    {
        Services.AddSingleton(ServiceSpy<ISignupService>.Wrap(new MockSignupService(), out var spy));
        Nav.NavigateTo("/email/verify?code=bad");
        var cut = Render<EmailConfirm>();
        await Eventually(() => Assert.Contains("ConfirmEmailAsync(verify, bad, , )", spy.Calls));
        await Task.Delay(100);
        Assert.Contains(T("Browser.EmailProgress"), cut.Markup);
        Assert.DoesNotContain(T("Browser.EmailDone"), cut.Markup);
    }

    [Fact]
    public void TheLauncherLoginIsFinishedAfterTheWaitForASignedInPlayer()
    {
        Services.AddSingleton(ServiceSpy<ISignupService>.Wrap(new MockSignupService(), out var spy));
        Nav.NavigateTo("/auto-login?id=login-7");
        var cut = Render<AutoLogin>();
        Assert.Equal(T("Browser.LoginProgress"), cut.Find("h2").TextContent);
        Assert.Single(cut.FindAll("span.spinner"));

        cut.WaitForAssertion(() => Assert.Equal(T("Browser.LoginDone"), cut.Find("h2").TextContent), Wait);
        Assert.Contains("AutoLoginAsync(login-7)", spy.Calls);
        Assert.Equal(T("Browser.CanClose"), cut.Find("h3").TextContent);
        Assert.Empty(cut.FindAll("span.spinner"));
        Assert.Equal(T("Browser.Delay"), cut.Find("p.delay").TextContent);
    }

    [Fact]
    public async Task ALoginThatFailsOpensTheSignInDialogAgain()
    {
        Services.AddSingleton(ServiceSpy<ISignupService>.Wrap(new MockSignupService(), out _));
        Nav.NavigateTo("/auto-login?id=bad");
        var cut = Render<AutoLogin>();
        await Eventually(() => Assert.Equal(typeof(Resurgence.Ui.Modals.LoginDialog), Modal.Type));
        Assert.Equal("none", Modal.Backdrop);
        Assert.Equal(T("Browser.LoginProgress"), cut.Find("h2").TextContent);
    }

    [Fact]
    public async Task WithoutAWebSessionTheSignInDialogOpensFirstAndTheLoginRunsAfterSigningIn()
    {
        var sessions = Services.GetRequiredService<ISessionService>();
        await sessions.SignOutAsync();
        Services.GetRequiredService<HostMode>().Mock = "browser:hold"; // the progress state stays: only the dialog is under test
        var cut = Render<AutoLogin>();
        Assert.Equal(typeof(Resurgence.Ui.Modals.LoginDialog), Modal.Type);

        await sessions.SignInAsync("hunter@example.test", "123456");

        Assert.Equal(T("Browser.LoginProgress"), cut.Find("h2").TextContent);
    }
}
