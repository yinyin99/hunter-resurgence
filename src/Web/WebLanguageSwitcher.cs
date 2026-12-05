using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Resurgence.Ui;

namespace Resurgence.Web;

/// <summary>The language travels as ?lang=, which the server turns into the culture cookie; the page is reloaded.</summary>
public sealed class WebLanguageSwitcher(NavigationManager nav, IJSRuntime js) : ILanguageSwitcher
{
    public void Set(string code) => _ = js.LeaveAsync(nav.GetUriWithQueryParameter("lang", code));
}
