using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Ui;
using Resurgence.Ui.Components;
using Resurgence.Ui.Pages.Signup;

namespace Resurgence.Tests.WebTests;

/// <summary>In the launcher (and on the mock site) a page for signed-in players shows the sign-in prompt, which goes through the start screen; after signing in the same address shows the page (#1294).</summary>
public sealed class SignInReturnTests : UiContext
{
    static readonly TimeSpan Slow = TimeSpan.FromSeconds(5);

    string Path() => "/" + Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().ToBaseRelativePath(Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri);

    [Theory]
    [InlineData("/help/day-mission", "/splash?next=%2Fhelp%2Fday-mission")]
    [InlineData("/leaderboards/hunterscore?page=2", "/splash?next=%2Fleaderboards%2Fhunterscore%3Fpage%3D2")]
    public void ThePromptSendsTheStartScreenTheAddressItCameFrom(string path, string href)
    {
        Services.GetRequiredService<BunitNavigationManager>().NavigateTo(path);
        var cut = Render<SignInRequired>();

        Assert.Equal(href, cut.Find("a.btn").GetAttribute("href"));
    }

    [Fact]
    public void SignedInTheStartGoesBackToThatPageNotToTheLaunchMap()
    {
        Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/signup/start?next=%2Fhelp%2Fday-mission");
        var cut = Render<Start>();

        cut.WaitForAssertion(() => Assert.Equal("/help/day-mission", Path()), Slow);  // the mock start takes 1.2 s
    }

    [Fact]
    public async Task SignedOutTheStartCarriesItToTheSignIn()
    {
        await Services.GetRequiredService<ISessionService>().SignOutAsync();
        Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/signup/start?next=%2Fleaderboards");
        var cut = Render<Start>();

        cut.WaitForAssertion(() => Assert.EndsWith("/signup/page0/steam?next=%2Fleaderboards", Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri), Slow);
    }

    [Fact]
    public void TheDestinationIsCarriedAsAQueryOfTheNextScreenOnlyWhenItIsOne()
    {
        Assert.Equal("/signup/start?next=%2Fhelp%2Fday-mission", LauncherGuard.WithNext("/signup/start", "/help/day-mission"));
        Assert.Equal("/signup/start", LauncherGuard.WithNext("/signup/start", "//elsewhere.test"));
        Assert.Equal("/signup/start", LauncherGuard.WithNext("/signup/start", null));
    }

    [Theory]
    [InlineData("//elsewhere.test/x")]
    [InlineData("https://elsewhere.test/x")]
    [InlineData("/\\elsewhere.test")]
    [InlineData("/splash?next=/store")]
    [InlineData("/signup/start")]
    [InlineData("store")]
    [InlineData("")]
    [InlineData(null)]
    public void OnlyAPathOfTheAppIsADestination(string? next) => Assert.Null(LauncherGuard.Destination(next));

    [Theory]
    [InlineData("/")]
    [InlineData("/help/day-mission")]
    [InlineData("/leaderboards/hunterscore?page=2")]
    public void APathOfTheAppIsKept(string next) => Assert.Equal(next, LauncherGuard.Destination(next));
}
