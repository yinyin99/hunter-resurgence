using Microsoft.Web.WebView2.Core;
using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

public class WebViewRecoveryTests
{
    // #1482: a page built again opens where the old one was (the app's origin is https://0.0.0.1/ in the WPF BlazorWebView of .NET 10; with 0.0.0.0 every rebuild went back to the splash)
    [Theory]
    [InlineData("https://0.0.0.1/store?tab=ammo", "/store?tab=ammo")]
    [InlineData("https://0.0.0.1/", "/")]
    [InlineData("https://example.org/store", null)]
    [InlineData("http://0.0.0.1/store", null)]
    [InlineData("https://0.0.0.1:8443/store", null)]
    [InlineData(null, null)]
    public void APageBuiltAgainKeepsTheRouteOfTheApp(string? source, string? route) =>
        Assert.Equal(route, Resurgence.Launcher.MainWindow.Route(source is null ? null : new Uri(source)));

    [Theory]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessExited, "reload")]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive, "reload")]
    [InlineData(CoreWebView2ProcessFailedKind.GpuProcessExited, "reload")]
    [InlineData(CoreWebView2ProcessFailedKind.BrowserProcessExited, "recreate")]
    [InlineData(CoreWebView2ProcessFailedKind.UtilityProcessExited, "")]
    public void AFailedProcessAsksForTheMatchingRecovery(CoreWebView2ProcessFailedKind kind, string expected)
    {
        var asked = "";
        MainWindow.Handle(kind, () => asked += "reload", () => asked += "recreate");
        Assert.Equal(expected, asked);
    }
}
