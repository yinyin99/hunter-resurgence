using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Services.Mocks;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

/// <summary>The start's Steam state: "Starting Steam…" with the button while the launcher waits, one line after a start without Steam (docs/website.md#starting-without-steam).</summary>
public sealed class SteamStartTests : UiContext
{
    MockLauncherBridge Use(string? state)
    {
        var bridge = new MockLauncherBridge(NullLogger<MockLauncherBridge>.Instance, state);
        Services.AddSingleton<Resurgence.Services.ILauncherBridge>(bridge);
        return bridge;
    }

    [Fact]
    public async Task WhileWaitingForSteamTheButtonEndsTheWaitAndTheStartGoesOnWithoutSteam()
    {
        var bridge = Use("steam:wait");
        var cut = Render<SteamStart>();
        Assert.Empty(cut.FindAll(".steam-start"));

        var start = Task.Run(() => bridge.StartGame("x"));
        cut.WaitForAssertion(() => Assert.Equal("Starting Steam…", cut.Find(".steam-start .text").TextContent));
        Assert.Equal("Start without Steam", cut.Find("#start-without-steam").TextContent);
        Assert.Empty(cut.FindAll("#no-steam-note")); // not yet: the start has not finished

        cut.Find("#start-without-steam").Click();
        Assert.True((await start).Ok);
        cut.WaitForAssertion(() => Assert.Equal("Started without Steam: Steam achievements are off for this session.", cut.Find("#no-steam-note .text").TextContent));
        Assert.Empty(cut.FindAll("#start-without-steam"));
        Assert.Equal("nosteam", bridge.LastStartMode);
        Assert.NotEmpty(cut.FindAll("#router-hint")); // under the Steam line
    }

    [Fact]
    public async Task WhileAStartWaitsForTheLastGameToCloseTheLauncherSaysSoAndThenTheStartGoesOn()
    {
        var bridge = Use("leftover:wait");
        bridge.Pause = TimeSpan.FromMilliseconds(500);
        var cut = Render<SteamStart>();
        var start = Task.Run(() => bridge.StartGame("x"));
        cut.WaitForAssertion(() => Assert.Equal("Closing the previous game…", cut.Find("#closing-game .text").TextContent));
        Assert.True((await start).Ok);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#closing-game")));
        Assert.Null(bridge.ClosingGame);
    }

    [Fact]
    public async Task WhileTheGameIsClosedTheLauncherSaysSoAndTheGoneNoteOfTheLastStartDoesNotComeBack()
    {
        var bridge = Use("leftover:wait");
        bridge.Pause = TimeSpan.FromMilliseconds(500);
        var cut = Render<SteamStart>();
        await Task.Run(() => bridge.StartGame("x"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#no-steam-note")));
        await cut.InvokeAsync(() => cut.Instance.Dismiss());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#no-steam-note")));

        var close = bridge.CloseGameAsync();
        cut.WaitForAssertion(() => Assert.Equal("Closing the game…", cut.Find("#closing-game .text").TextContent));
        Assert.True((await close).Ok);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#closing-game")));
        Assert.Empty(cut.FindAll("#no-steam-note"));
    }

    [Fact]
    public void WithoutSteamInstalledTheStartDoesNotWaitAndSaysSo()
    {
        var bridge = Use("steam:none");
        var cut = Render<SteamStart>();
        Assert.True(bridge.StartGame("x").Ok);
        Assert.False(bridge.WaitingForSteam);
        cut.WaitForAssertion(() => Assert.Equal("Started without Steam: Steam achievements are off for this session.", cut.Find("#no-steam-note .text").TextContent));
    }

    [Fact]
    public void AStartWithSteamOnlyHintsThatTheRouterSearchTakesTime()
    {
        var bridge = Use(null);
        var cut = Render<SteamStart>();
        Assert.Empty(cut.FindAll(".steam-start"));
        Assert.True(bridge.StartGame("x").Ok);
        Assert.Equal("steam", bridge.LastStartMode);
        cut.WaitForAssertion(() => Assert.Equal("Starting a hunt can take up to 30 seconds while the game looks for your router. Its window may not respond: please wait.", cut.Find("#router-hint").TextContent));
        Assert.Single(cut.FindAll("#no-steam-note .text")); // no Steam line besides it
    }

    // #1217: the router hint is up for 30 s, the game may exit before: the panel must not hide the exit dialog
    [Fact]
    public void TheStartPanelGoesWhenTheGameExits()
    {
        var bridge = Use(null);
        var modal = Services.GetRequiredService<ModalService>();
        var page = Render<SteamStart>();
        Assert.True(bridge.StartGame("x").Ok);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#router-hint")));

        modal.GameEnded(new Resurgence.Services.GameExit(0, 12, "steam", true, "closed", Router: true));
        Assert.Equal(typeof(GameExitDialog), modal.Type);
        var inside = Render<SteamStart>(p => p.Add(a => a.Inside, true));
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".steam-start")));
        Assert.Empty(inside.FindAll(".steam-start"));

        Assert.True(bridge.StartGame("x").Ok); // the next start brings the hint back
        page.WaitForAssertion(() => Assert.NotEmpty(inside.FindAll("#router-hint")));
    }

    [Fact]
    public void AFailedDirectSessionStartedAgainWithTheOldSetupSaysSoOnTheNoteLine()
    {
        var bridge = Use("direct:retry");
        var cut = Render<SteamStart>();
        Assert.True(bridge.StartGame("x").Ok);
        Assert.Equal("steam", bridge.LastStartMode); // a start with Steam: only the direct connection's note
        cut.WaitForAssertion(() => Assert.Equal("The game could not connect to the server directly: it starts again with the old connection setup.", cut.Find("#no-steam-note .text").TextContent));
    }

    [Fact]
    public void ANoteThatArrivesWhileAnotherIsShownGoesTooAtAClickOrAfterItsTime()
    {
        var shell = JSInterop.SetupModule("./_content/Resurgence.Ui/shell.js");
        shell.SetupVoid("onceClick", _ => true).SetVoidResult();
        var bridge = Use("direct:retry");
        var cut = Render<SteamStart>();
        Assert.True(bridge.StartGame("x").Ok);
        cut.WaitForAssertion(() => shell.VerifyInvoke("onceClick", 1));
        // the next start's note arrives while this one is shown: its click listener and timer are set anew
        Assert.True(bridge.StartGame("x").Ok);
        cut.WaitForAssertion(() => Assert.True(shell.Invocations["onceClick"].Count >= 2));
    }

    [Fact]
    public void AnOpenDialogShowsTheLineInsideItAndNotOnThePage()
    {
        var bridge = Use("steam:none");
        bridge.StartGame("x");
        var page = Render<SteamStart>();
        var inside = Render<SteamStart>(p => p.Add(a => a.Inside, true));
        Assert.NotEmpty(page.FindAll("#no-steam-note"));
        Assert.Empty(inside.FindAll("#no-steam-note"));

        Services.GetRequiredService<ModalService>().Show<AlertDialog>();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("#no-steam-note")));
        inside.WaitForAssertion(() => Assert.NotEmpty(inside.FindAll("#no-steam-note")));
    }

    [Fact]
    public async Task TheNoteGoesAtAClickAndComesBackAtTheNextStartAndAClickDuringTheWaitLeavesTheWaitAlone()
    {
        var bridge = Use("steam:wait");
        var cut = Render<SteamStart>();
        var start = Task.Run(() => bridge.StartGame("x"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#start-without-steam")));
        await cut.InvokeAsync(() => cut.Instance.Dismiss()); // a click elsewhere while it waits: nothing waits to go
        Assert.NotEmpty(cut.FindAll("#start-without-steam"));
        bridge.StartWithoutSteam();
        await start;
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#no-steam-note"))); // the note is still shown after the wait

        await cut.InvokeAsync(() => cut.Instance.Dismiss());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#no-steam-note")));

        Task.Run(() => bridge.StartGame("x")); // the next start: its wait, then its note
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#start-without-steam")));
        bridge.StartWithoutSteam();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#no-steam-note")));
    }

    [Fact]
    public async Task ADismissedNoteStaysGoneWhenADialogOpensAndCloses()
    {
        var bridge = Use("steam:none");
        bridge.StartGame("x");
        var modal = Services.GetRequiredService<ModalService>();
        var page = Render<SteamStart>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#no-steam-note")));
        await page.InvokeAsync(() => page.Instance.Dismiss());
        var inside = Render<SteamStart>(p => p.Add(a => a.Inside, true));
        modal.Show<AlertDialog>();
        inside.WaitForAssertion(() => Assert.Empty(inside.FindAll("#no-steam-note"))); // the copy inside the dialog does not bring it back
        modal.Close();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("#no-steam-note")));
    }
}
