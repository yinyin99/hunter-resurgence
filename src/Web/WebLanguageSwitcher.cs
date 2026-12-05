using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Resurgence.Ui;

namespace Resurgence.Web;

/// <summary>The language travels as ?lang=, which the server turns into the culture cookie; the page is reloaded.</summary>
public sealed class WebLanguageSwitcher(NavigationManager nav, IJSRuntime js, ILogger<WebLanguageSwitcher> log) : ILanguageSwitcher
{
    public void Set(string code) => _ = Leave(nav.GetUriWithQueryParameter("lang", code));

    /// <summary>The interface is synchronous: the load runs on, and a failure other than a closed page (which is no error) is logged, not lost.</summary>
    async Task Leave(string url)
    {
        try { await js.LeaveAsync(url); }
        catch (Exception e) { log.LogWarning(e, "The language switch could not reload the page"); }
    }
}
