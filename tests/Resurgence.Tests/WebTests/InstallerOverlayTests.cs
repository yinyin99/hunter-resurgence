using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Ui.Components;

namespace Resurgence.Tests.WebTests;

public sealed class InstallerOverlayTests : UiPageContext
{
    sealed class Patch(PatchStatus status) : IPatchService
    {
        public volatile PatchStatus Status = status;
        public Task<PatchStatus> StatusAsync() => Task.FromResult(Status);
    }

    IRenderedComponent<InstallerOverlay> Show(PatchStatus status)
    {
        Services.AddSingleton<IPatchService>(new Patch(status));
        return Render<InstallerOverlay>();
    }

    [Fact]
    public void WhenThereIsNothingToInstallNothingIsDrawn()
    {
        Assert.Equal("", Show(PatchStatus.Idle).Markup.Trim());
    }

    [Theory]
    [InlineData(DownloadKind.Full, "Installer.DownloadingGame")]
    [InlineData(DownloadKind.Patch, "Installer.DownloadingUpdate")]
    [InlineData(DownloadKind.Launcher, "Installer.DownloadingUpdate")]
    public void ADownloadShowsItsTextTheBarAndAWholePercent(DownloadKind kind, string key)
    {
        var cut = Show(new(PatchState.Downloading, kind, 0.678));
        Assert.Equal(T(key), cut.Find("div.text").TextContent);
        Assert.Equal("width:67%", cut.Find("div.fill").GetAttribute("style"));
        Assert.Equal("67%", cut.Find("div.number").TextContent);
    }

    [Fact]
    public void ADownloadOfUnknownSizeShowsAFullBarAndNoNumber()
    {
        var cut = Show(new(PatchState.Downloading, DownloadKind.Full, -1));
        Assert.Equal("width:100%", cut.Find("div.fill").GetAttribute("style"));
        Assert.Empty(cut.FindAll("div.number"));
    }

    [Fact]
    public void VerifyingShowsAFullBarWithoutANumber()
    {
        var cut = Show(new(PatchState.Verifying));
        Assert.Equal(T("Installer.Verifying"), cut.Find("div.text").TextContent);
        Assert.Equal("width:100%", cut.Find("div.fill").GetAttribute("style"));
        Assert.Empty(cut.FindAll("div.number"));
    }

    [Fact]
    public void InstallingHasThreeDotsAndNoBar()
    {
        var cut = Show(new(PatchState.Extracting));
        Assert.Equal(T("Installer.Installing"), cut.Find("div.text").TextContent);
        Assert.Empty(cut.FindAll("div.track"));
        Assert.Equal(3, cut.FindAll("div.dots i").Count);
        Assert.Single(cut.FindAll("div.dots i.on"));
    }

    [Theory]
    [InlineData(PatchStep.Checksum)]
    [InlineData(PatchStep.Files)]
    public void PatchingCountsFilesWithABarAndTheirPercent(PatchStep step)
    {
        var cut = Show(new(PatchState.Patching, Step: step, Done: 2, Total: 8, Progress: 0.25));
        Assert.Equal(T("Installer.Updating", 2, 8), cut.Find("div.text").TextContent);
        Assert.Equal("width:25%", cut.Find("div.fill").GetAttribute("style"));
        Assert.Equal("25%", cut.Find("div.number").TextContent);
    }

    [Fact]
    public void FinishingThePatchSaysItIsCompleteWithNoBar()
    {
        var cut = Show(new(PatchState.Patching, Step: PatchStep.Finishing));
        Assert.Equal(T("Installer.UpdateComplete"), cut.Find("div.text").TextContent);
        Assert.Empty(cut.FindAll("div.track"));
    }

    [Fact]
    public void WhenDoneItSaysReady()
    {
        var cut = Show(new(PatchState.Done));
        Assert.Equal(T("Installer.Ready"), cut.Find("div.text").TextContent);
        Assert.Empty(cut.FindAll("div.track"));
    }
}
