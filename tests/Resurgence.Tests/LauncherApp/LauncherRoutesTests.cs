using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Launcher;
using Resurgence.Tests.WebTests;
using Resurgence.Ui;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The launcher's list of pictures can arrive late (#1118): every screen draws the slots that were boxes without a page change, whatever its layout.</summary>
public sealed class LauncherRoutesTests : UiContext
{
    [Theory]
    [InlineData("/splash", "logo-splash")]   // SignupLayout: the splash and the signup flow
    [InlineData("/feed", "logo-bar")]        // ShellLayout: the pages
    public void APictureListThatArrivesLateIsDrawnOnEveryScreen(string path, string slot)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var mode = Services.GetRequiredService<HostMode>();
        (mode.Launcher, mode.Mock) = (true, "start:hold"); // the splash stays
        var images = Services.GetRequiredService<AssetImages>();
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo(path);
        var cut = Render<Routes>();
        Assert.NotEmpty(cut.FindAll($"[aria-label={slot}]"));
        Assert.Empty(cut.FindAll($"img[alt={slot}]"));

        images.Replace(new Dictionary<string, string> { [slot + ".png"] = "1f", ["page-bg.png"] = "2" });

        cut.WaitForAssertion(() => Assert.Equal("/images/" + slot + ".png?v=1f", cut.Find($"img[alt={slot}]").GetAttribute("src")));
        if (path == "/feed") Assert.Contains("/images/page-bg.png?v=2", cut.Find("div.shell").GetAttribute("style")); // the shell's own page picture
    }
}
