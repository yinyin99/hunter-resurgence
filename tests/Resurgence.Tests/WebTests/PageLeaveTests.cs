using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Resurgence.Services;
using Resurgence.Ui;
using Resurgence.Ui.Components;
using Resurgence.Ui.Shell;

namespace Resurgence.Tests.WebTests;

/// <summary>A visitor who leaves or reloads a page logs no unhandled error (#450): the links to the server's pages are the browser's own, and a call that leaves
/// by code takes a closed page for what it is.</summary>
public sealed class PageLeaveTests : UiContext
{
    IJSRuntime Js => Services.GetRequiredService<IJSRuntime>();

    [Fact]
    public async Task LeavingLoadsTheAddress()
    {
        JSInterop.SetupVoid("location.assign", "/feed").SetVoidResult();

        await Js.LeaveAsync("/feed");

        Assert.Equal("/feed", Assert.Single(JSInterop.Invocations, i => i.Identifier == "location.assign").Arguments[0]);
    }

    [Fact]
    public async Task APageThatClosedMeanwhileIsNoError()
    {
        JSInterop.SetupVoid("location.assign", _ => true).SetException(new JSDisconnectedException("the circuit is disposed"));
        await Js.LeaveAsync("/feed");

        JSInterop.SetupVoid("location.assign", _ => true).SetCanceled();
        await Js.LeaveAsync("/feed");
    }

    [Fact]
    public async Task AnotherFailureIsStillAnError()
    {
        JSInterop.SetupVoid("location.assign", _ => true).SetException(new JSException("blocked"));

        await Assert.ThrowsAsync<JSException>(() => Js.LeaveAsync("/feed"));
    }

    /// <summary>A website with a community server: its sign-in is a page load of the server's own path.</summary>
    void WithServer() => Services.AddSingleton<ISessionService>(new ServerSessionService(new HttpClient { BaseAddress = new Uri("http://server.test") }, new ServerCookie(), NullLogger<ServerSessionService>.Instance));

    // not a click handler that calls NavigateTo(forceLoad): the call waits for the browser's answer, which a page that is leaving never sends
    [Fact]
    public void ThePublicBarsSignInIsALinkTheBrowserFollowsAndAlwaysNamesThePageThePlayerIsOn()
    {
        WithServer();
        var nav = Services.GetRequiredService<BunitNavigationManager>();
        nav.NavigateTo("/store");
        var cut = Render<PublicBar>();

        var link = cut.Find("a.toggle");
        Assert.Equal("/auth/steam/login?next=%2Fstore", link.GetAttribute("href"));
        Assert.Equal("_top", link.GetAttribute("target"));  // Blazor's router leaves a link with a target alone

        nav.NavigateTo("/download");

        cut.WaitForAssertion(() => Assert.Equal("/auth/steam/login?next=%2Fdownload", cut.Find("a.toggle").GetAttribute("href")));
    }

    [Fact]
    public void ThePromptsSignInIsThatLinkToo()
    {
        WithServer();
        Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/missions/daily");
        var link = Render<SignInRequired>().Find("a.btn");

        Assert.Equal("/auth/steam/login?next=%2Fmissions%2Fdaily", link.GetAttribute("href"));
        Assert.Equal("_top", link.GetAttribute("target"));
    }

    [Fact]
    public void TheWebsitesDiscordLinkIsTheBrowsersToo()
    {
        var link = Render<DiscordLinkButton>().Find("a");  // the mock's /discord/link, on the website

        Assert.Equal("/discord/link", link.GetAttribute("href"));
        Assert.Equal("_top", link.GetAttribute("target"));
    }
}
