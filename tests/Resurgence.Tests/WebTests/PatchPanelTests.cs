using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui;
using Resurgence.Ui.Shell;

namespace Resurgence.Tests.WebTests;

public sealed class PatchPanelTests : UiPageContext
{
    sealed class Patch(PatchStatus status) : IPatchService
    {
        public volatile PatchStatus Status = status;
        public Task<PatchStatus> StatusAsync() => Task.FromResult(Status);
    }

    string Size(long bytes) => Fmt.Size(Services.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<Strings>>(), bytes);

    static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    Patch Serve(PatchStatus status)
    {
        var p = new Patch(status);
        Services.AddSingleton<IPatchService>(p);
        return p;
    }

    [Fact]
    public void WhileNothingHappensThePanelDrawsNothing()
    {
        Serve(PatchStatus.Idle);
        Assert.Equal("", Render<PatchPanel>().Markup.Trim());
    }

    [Fact]
    public void TheSteamOnlyNoticeCoversTheWholeWindowAndLinksToTheStore()
    {
        Serve(new(PatchState.Ready, Notice: LauncherNotice.SteamOnly));
        var cut = Render<PatchPanel>();
        Assert.Contains("full", cut.Find(".overlay").ClassList);
        Assert.Equal(T("Patch.SteamOnlyTitle"), cut.Find("h1").TextContent);
        Assert.Equal(T("Patch.SteamOnlyText"), cut.Find("p").TextContent);
        Assert.Equal(T("Patch.GoToSteam"), cut.Find(".box .btn-large").TextContent); // no link configured in the test's branding: plain text
        Assert.Empty(cut.FindAll(".bar"));
    }

    [Fact]
    public void ASteamUpdateNoticeNamesTheUpdate()
    {
        Serve(new(PatchState.Ready, Notice: LauncherNotice.SteamUpdate));
        var cut = Render<PatchPanel>();
        Assert.Equal(T("Patch.SteamUpdateTitle"), cut.Find("h1").TextContent);
        Assert.Equal(T("Patch.SteamUpdateText"), cut.Find("p").TextContent);
        Assert.DoesNotContain("full", cut.Find(".overlay").ClassList);
    }

    [Fact]
    public void ALauncherUpdateShowsTheBarWithTheDownloadAndItsPercent()
    {
        Serve(new(PatchState.Downloading, DownloadKind.Launcher, 0.456, "launcher.zip", 2048, 1024));
        var cut = Render<PatchPanel>();

        Assert.Equal(T("Patch.LauncherTitle"), cut.Find("h1").TextContent);
        Assert.Equal(3, cut.FindAll(".cogs > *").Count);
        Assert.Contains("above-bar", cut.Find(".overlay").ClassList);
        Assert.StartsWith(T("Patch.StateDownloading"), cut.Find(".bar .state").TextContent);
        Assert.Equal(T("Patch.Downloading", T("Patch.KindLauncher"), "launcher.zip", Size(2048), Size(1024)), cut.Find(".bar .info").TextContent);
        Assert.Equal("45%", cut.Find(".bar .percent").TextContent);
    }

    [Fact]
    public void AFullDownloadBlocksUntilGotItButTheBarStays()
    {
        Serve(new(PatchState.Downloading, DownloadKind.Full, 5, "game.zip"));
        var cut = Render<PatchPanel>();
        Assert.Equal(T("Patch.FullTitle"), cut.Find("h1").TextContent);
        Assert.Equal("100%", cut.Find(".bar .percent").TextContent); // a progress past the end is cut to 100

        Click(cut, "button.btn-large");

        Assert.Empty(cut.FindAll(".overlay"));
        Assert.Single(cut.FindAll(".bar"));
    }

    [Fact]
    public void APatchListsItsNotesAndGotItDismissesThem()
    {
        Serve(new(PatchState.Downloading, DownloadKind.Patch, 0.1, "p.zip", Notes: [new("1.2", "Fixes one"), new("1.3", "Fixes two")]));
        var cut = Render<PatchPanel>();

        Assert.Equal(T("Patch.NewTitle"), cut.Find("h1").TextContent);
        var notes = cut.FindAll("details.changelog");
        Assert.Equal(2, notes.Count);
        Assert.Contains(T("Patch.UpdateTitle", "1.2"), notes[0].QuerySelector("summary")!.TextContent);
        Assert.Equal("Fixes two", notes[1].QuerySelector(".changelog-body")!.TextContent);

        Click(cut, "button.btn-large");
        Assert.Empty(cut.FindAll(".overlay"));
    }

    [Fact]
    public void APatchWithoutNotesHasNoNotesList()
    {
        Serve(new(PatchState.Downloading, DownloadKind.Patch, 0.1, "p.zip"));
        Assert.Empty(Render<PatchPanel>().FindAll(".notes"));
    }

    [Fact]
    public void ALauncherThatUpdatedItselfRestartsOnOk()
    {
        Serve(new(PatchState.Ready, Notice: LauncherNotice.LauncherReady));
        var bridge = ServiceSpy<ILauncherBridge>.Wrap(new MockLauncherBridge(Microsoft.Extensions.Logging.Abstractions.NullLogger<MockLauncherBridge>.Instance), out var spy);
        Services.AddSingleton(bridge);
        var cut = Render<PatchPanel>();
        Assert.Equal(T("Patch.LauncherReady"), cut.Find("p").TextContent);

        Click(cut, "button");

        Assert.Contains("RestartLauncher()", spy.Calls);
        Assert.Empty(cut.FindAll(".overlay"));
    }

    [Theory]
    [InlineData(PatchState.Verifying, "Patch.StateVerifying")]
    [InlineData(PatchState.Extracting, "Patch.StateExtracting")]
    public void VerifyingAndExtractingShowTheirStateWithNoPercent(PatchState state, string key)
    {
        Serve(new(state));
        var cut = Render<PatchPanel>();
        Assert.StartsWith(T(key), cut.Find(".bar .state").TextContent);
        Assert.Empty(cut.FindAll(".percent"));
        Assert.Empty(cut.FindAll(".overlay"));
    }

    [Fact]
    public void PatchingNamesTheFileItChecksThenCountsFilesThenFinishes()
    {
        var p = Serve(new(PatchState.Patching, Step: PatchStep.Checksum, Done: 3, Total: 9, Item: "a.dat", Progress: 0.333));
        var cut = Render<PatchPanel>();
        Assert.Equal(T("Patch.Checksum", 3, 9, "a.dat"), cut.Find(".bar .info").TextContent);
        Assert.Equal("33%", cut.Find(".percent").TextContent);

        p.Status = new(PatchState.Patching, Step: PatchStep.Files, Done: 4, Total: 9, Progress: 0.5);
        cut.WaitForAssertion(() => Assert.Equal(T("Patch.File", 4, 9), cut.Find(".bar .info").TextContent), Wait);
        Assert.Equal("50%", cut.Find(".percent").TextContent);

        p.Status = new(PatchState.Patching, Step: PatchStep.Finishing);
        cut.WaitForAssertion(() => Assert.Equal(T("Patch.Finishing"), cut.Find(".bar .info").TextContent), Wait);
        Assert.Empty(cut.FindAll(".percent"));

        p.Status = new(PatchState.Patching, Step: PatchStep.Error);
        cut.WaitForAssertion(() => Assert.Equal(T("Patch.PatchError"), cut.Find(".bar .info").TextContent), Wait);
    }

    [Fact]
    public void WhenTheWorkIsDoneTheBarReadsReadyAndWaitsForTheMouse()
    {
        var shell = JSInterop.SetupModule("./_content/Resurgence.Ui/shell.js");
        shell.SetupVoid("onceMouse", _ => true).SetVoidResult();
        var p = Serve(new(PatchState.Done));

        var cut = Render<PatchPanel>();

        Assert.Equal(T("Patch.StateReady"), cut.Find(".bar .state").TextContent); // no dots on READY
        Assert.Equal(T("Patch.Done"), cut.Find(".bar .info").TextContent);
        cut.WaitForAssertion(() => shell.VerifyInvoke("onceMouse"));

        // the next download starts afresh
        p.Status = PatchStatus.Idle;
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".bar")), Wait);
    }

    [Fact]
    public async Task ReadyGoesAwayAfterTheMouseMovedAndTheTimeItStays()
    {
        JSInterop.SetupModule("./_content/Resurgence.Ui/shell.js").SetupVoid("onceMouse", _ => true).SetVoidResult();
        Serve(new(PatchState.Done));
        var cut = Render<PatchPanel>(p => p.Add(c => c.DoneStays, TimeSpan.Zero));
        Assert.Single(cut.FindAll(".bar"));

        await cut.InvokeAsync(() => cut.Instance.Moved());

        Assert.Empty(cut.FindAll(".bar"));
    }
}
