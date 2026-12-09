using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui;
using Resurgence.Ui.Layouts;
using Resurgence.Ui.Modals;
using Resurgence.Ui.Pages.Signup;
using Resurgence.Ui.Shell;

namespace Resurgence.Tests.WebTests;

public sealed class SignupFlowTests : UiPageContext
{
    [Fact]
    public void TheLauncherDrawsTheSignupPagesOnTheLeatherFrame()
    {
        Services.GetRequiredService<HostMode>().Launcher = true;
        Nav.NavigateTo("/signup/page0");
        var cut = Render<SignupLayout>(p => p.Add(l => l.Body, (Microsoft.AspNetCore.Components.RenderFragment)(b => b.AddMarkupContent(0, "<p id='page'>inner</p>"))));
        Assert.DoesNotContain("blank", cut.Find("div.su").ClassList);
        Assert.Equal("inner", cut.Find("#page").TextContent);
        Assert.Contains("frame-leather", cut.Markup);
    }

    [Fact]
    public async Task WithoutASessionALaterSignupPageIsBlankAndTheSignInDialogOpens()
    {
        Services.GetRequiredService<HostMode>().Launcher = true;
        await Services.GetRequiredService<ISessionService>().SignOutAsync();
        Nav.NavigateTo("/signup/page2");

        var cut = Render<SignupLayout>(p => p.Add(l => l.Body, (Microsoft.AspNetCore.Components.RenderFragment)(b => b.AddMarkupContent(0, "<p id='page'>inner</p>"))));

        Assert.Contains("blank", cut.Find("div.su").ClassList);
        Assert.Empty(cut.FindAll("#page"));
        Assert.Equal(typeof(LoginDialog), Modal.Type);
        Assert.Equal("none", Modal.Backdrop);
    }

    [Fact]
    public async Task TheFirstSignupPageNeedsNoSessionAndSigningInShowsTheLaterOnes()
    {
        var sessions = Services.GetRequiredService<ISessionService>();
        Services.GetRequiredService<HostMode>().Launcher = true;
        await sessions.SignOutAsync();
        Nav.NavigateTo("/signup/page0");
        var cut = Render<SignupLayout>(p => p.Add(l => l.Body, (Microsoft.AspNetCore.Components.RenderFragment)(b => b.AddMarkupContent(0, "<p id='page'>inner</p>"))));
        Assert.Single(cut.FindAll("#page"));
        Assert.Null(Modal.Type);

        Nav.NavigateTo("/signup/page1");
        await sessions.SignInWithBrowserAsync();
        cut.Render();

        Assert.Single(cut.FindAll("#page"));
    }

    [Fact]
    public void TheWebsiteHasNoSignupPagesAndGoesToTheFeed()
    {
        Render<SignupLayout>();
        Assert.EndsWith("/feed", Nav.Uri);
    }

    [Fact]
    public async Task WithoutAServerThePublicBarsOneSteamButtonSignsTheMockSessionIn()
    {
        var sessions = new MockSessionService();
        await sessions.SignOutAsync();
        Services.AddSingleton<ISessionService>(sessions);
        var cut = Render<PublicBar>();
        Assert.Empty(cut.FindAll("input, form"));
        Assert.Contains(T("Signin.Steam"), cut.Find("button.toggle").TextContent);

        cut.Find("button.toggle").Click();

        Assert.Equal("Hunter01", (await sessions.CurrentAsync())?.Handle);
    }

    [Fact]
    public void WithAServerSignInThePublicBarLinksToItAndFollowsThePageTheVisitorIsOn()
    {
        var sessions = ServiceSpy<ISessionService>.Wrap(new MockSessionService(), out var spy);
        spy.Replace[nameof(ISessionService.SignInUrl)] = a => "/auth/login?next=" + a[0];
        Services.AddSingleton(sessions);
        Nav.NavigateTo("/store");
        var cut = Render<PublicBar>();
        Assert.Equal("/auth/login?next=/store", cut.Find("a.toggle").GetAttribute("href"));
        Assert.Empty(cut.FindAll("form"));

        cut.InvokeAsync(() => Nav.NavigateTo("/help"));

        cut.WaitForAssertion(() => Assert.Equal("/auth/login?next=/help", cut.Find("a.toggle").GetAttribute("href")));
    }

    [Fact]
    public void CancellingTheLoginDialogGoesBackToTheStart()
    {
        Modal.Show<LoginDialog>();
        var cut = Render<LoginDialog>();
        Assert.Equal(T("Dialog.Login.Title"), cut.Find("h2").TextContent);
        Assert.Equal(T("Signin.Steam"), cut.Find("button[type=submit]").TextContent);

        cut.Find("button[type=button]").Click();

        Assert.Null(Modal.Type);
        Assert.EndsWith("/signup/start", Nav.Uri);
    }

    [Fact]
    public void ALoginInTheDialogClosesIt()
    {
        Modal.Show<LoginDialog>();
        var cut = Render<LoginDialog>();
        Assert.Empty(cut.FindAll("input"));
        cut.Find("form").Submit();
        Assert.Null(Modal.Type);
    }

    [Fact]
    public void TheFirstSignupPageHasOneSteamButtonAndNoChoice()
    {
        var cut = Render<Page0>();
        Assert.Equal([T("Signin.Steam")], cut.FindAll("button").Select(b => b.TextContent));
        Assert.Empty(cut.FindAll("input"));
        Assert.Contains(T("Signup.SteamIntro"), cut.Markup);
    }

    [Fact]
    public void SigningInOnTheFirstPageGoesThroughTheStartCarryingTheNextPage()
    {
        Nav.NavigateTo("/signup/page0?next=%2Fstore");
        var cut = Render<Page0>();
        cut.Find("form").Submit();
        Assert.Contains("/signup/start", Nav.Uri);
        Assert.Contains("next=", Nav.Uri);
    }

    [Fact]
    public void TheSplashStaysWithItsErrorAndOtherwiseGoesOnToTheStart()
    {
        Nav.NavigateTo("/splash?error=" + Uri.EscapeDataString("no-game: The game is not installed."));
        var withError = Render<Splash>();
        Assert.Equal(T("Splash.Error"), withError.Find(".message h1").TextContent);
        Assert.Equal("no-game: The game is not installed.", withError.Find(".message div").TextContent);
        Assert.DoesNotContain("/signup/start", Nav.Uri);
    }

    [Fact]
    public async Task TheSplashGoesOnToTheStart()
    {
        Render<Splash>();
        Assert.True(SpinWait.SpinUntil(() => Nav.Uri.EndsWith("/signup/start"), TimeSpan.FromSeconds(10)), Nav.Uri);
    }

    [Fact]
    public async Task TheSplashCanBeHeldByTheDevelopmentHook()
    {
        Services.GetRequiredService<HostMode>().Mock = "start:hold";
        var cut = Render<Splash>();
        await Task.Delay(100, Xunit.TestContext.Current.CancellationToken);
        Assert.DoesNotContain("/signup/start", Nav.Uri);
        Assert.Empty(cut.FindAll(".message"));
    }

    [Fact]
    public async Task TheStartSendsEachOutcomeWhereItBelongs()
    {
        var sessions = ServiceSpy<ISessionService>.Wrap(new MockSessionService(), out var spy);
        Services.AddSingleton(sessions);
        var outcome = StartOutcome.NeedsSignup;
        spy.Replace[nameof(ISessionService.StartAsync)] = _ => Task.FromResult(outcome);
        Services.AddSingleton(ServiceSpy<IProfileService>.Wrap(new MockProfileService(null, new MockFriendsService(), new MockWalletState()), out var profile));

        Render<Start>();
        Assert.True(SpinWait.SpinUntil(() => Nav.Uri.EndsWith("/signup/page1"), TimeSpan.FromSeconds(10)), Nav.Uri);

        outcome = StartOutcome.LoggedOut;
        Render<Start>();
        Assert.True(SpinWait.SpinUntil(() => Nav.Uri.EndsWith("/signup/page0"), TimeSpan.FromSeconds(10)), Nav.Uri); // the launcher runs from Steam only

        outcome = StartOutcome.LoggedIn;
        Render<Start>();
        Assert.True(SpinWait.SpinUntil(() => Nav.Uri.EndsWith("/feed"), TimeSpan.FromSeconds(10)), Nav.Uri); // the mock hunter has played more than ten expeditions

        profile.Replace[nameof(IProfileService.ExpeditionCountAsync)] = _ => Task.FromResult(3);
        Render<Start>();
        Assert.True(SpinWait.SpinUntil(() => Nav.Uri.EndsWith("/launch-map/1"), TimeSpan.FromSeconds(10)), Nav.Uri); // a new hunter goes to the single player map
    }

    [Fact]
    public async Task ASignedInHunterGoesBackToThePageThatAskedForTheSignIn()
    {
        Nav.NavigateTo("/signup/start?next=%2Fstore");
        Render<Start>();
        Assert.True(SpinWait.SpinUntil(() => Nav.Uri.EndsWith("/store"), TimeSpan.FromSeconds(10)), Nav.Uri);
    }
}
