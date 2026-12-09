using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Ui;
using Resurgence.Ui.Pages;

namespace Resurgence.Tests.WebTests;

public sealed class DownloadPageTests : UiContext
{
    string? SetupLink(Dictionary<string, string> links)
    {
        Services.AddSingleton(new Branding(links));
        return Render<Download>().FindAll("a.get").SingleOrDefault()?.GetAttribute("href");
    }

    [Fact]
    public void WithoutAPinTheButtonIsTheLatestReleasesSetup() =>
        Assert.Equal("https://repo.test/o/r/releases/latest/download/HunterResurgence-win-Setup.exe", SetupLink(new() { ["link_source"] = "https://repo.test/o/r" }));

    [Fact]
    public void WithAPinTheButtonIsThatReleasesSetup() =>
        Assert.Equal("https://repo.test/o/r/releases/download/v1.2.3/HunterResurgence-win-Setup.exe", SetupLink(new() { ["link_source"] = "https://repo.test/o/r", ["setup_release"] = "v1.2.3" }));

    [Fact]
    public void WithoutTheRepositoryThereIsNoButtonPinned() => Assert.Null(SetupLink(new() { ["setup_release"] = "v1.2.3" }));
}
