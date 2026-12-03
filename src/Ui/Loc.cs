using Microsoft.AspNetCore.Components;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using System.Text.RegularExpressions;

namespace Resurgence.Ui;

public static class UiLocalization
{
    /// <summary>The framework's localizer for the resx texts, and the links of <paramref name="branding"/>.</summary>
    public static IServiceCollection AddUiLocalization(this IServiceCollection services, Branding branding) => services
        .AddLocalization()
        .AddSingleton(branding);
}

public static class LocHtml
{
    /// <summary>A text with markup holes: the text is HTML-encoded, then {0}, {1}, ... become the given tags (a translator moves the holes, never writes markup).</summary>
    public static MarkupString Html(this IStringLocalizer l, string key, params string[] tags) =>
        new(string.Format(CultureInfo.CurrentCulture, System.Net.WebUtility.HtmlEncode(l[key].Value), tags));

    /// <summary>A catalogue text drawn by hand: everything is HTML-encoded, then only its line breaks (<c>&lt;br/&gt;</c>) and bold (<c>&lt;b&gt;</c>, <c>&lt;/b&gt;</c>) are put back, so no other tag or attribute of the text is ever markup.</summary>
    public static MarkupString LineBreaksAndBold(string text) =>
        new(System.Net.WebUtility.HtmlEncode(text).Replace("&lt;br/&gt;", "<br/>").Replace("&lt;b&gt;", "<b>").Replace("&lt;/b&gt;", "</b>"));

    /// <summary>A plain text whose {0}, {1}, ... holes are strings or components (a link that falls back to plain text, a handle); the holes may move in a translation.</summary>
    public static RenderFragment Frag(this IStringLocalizer l, string key, params object[] holes) => b =>
    {
        var text = l[key].Value;
        var at = 0;
        foreach (var m in Regex.Matches(text, @"\{(\d+)\}").Cast<Match>())
        {
            b.AddContent(0, text[at..m.Index]);
            var hole = holes[int.Parse(m.Groups[1].Value)];
            if (hole is RenderFragment f) b.AddContent(1, f); else b.AddContent(2, hole.ToString());
            at = m.Index + m.Length;
        }
        b.AddContent(3, text[at..]);
    };
}
