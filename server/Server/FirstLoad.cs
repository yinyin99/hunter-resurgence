using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Resurgence.Server;

/// <summary>The game opens the in-game page twice at the start of a hunt (`/client#loading`, then `/client?cb=…` as soon as `connect` is answered). When the second load starts while the first page is still
/// loading its style sheets and scripts, the browser cancels the first, and the game takes that cancel for the failure of the second and shows its error page (#476). Served here, a `#loading` page has nothing left to
/// load once its HTML is parsed: each `<link rel="stylesheet">` becomes `rel="hr-defer"` and each `<script src>` a `data-hr-src`, and a small script puts them back in place, in their order, on the turn after
/// the window's `load` event, so the page's own load ends one round trip after the request and a later cancel can no longer be reported as a failure. Every other page (the menus: `#inventory`, `#missions`,
/// `#pause_menu`, … are opened once) gets them back at `DOMContentLoaded`, before its load ends, so the load waits for them as on the original page and the game shows its browser only once the page is built
/// (#1652: a load that ended on the bare page showed the previous page's last picture and a black gap). A reply the browser must revalidate (`Cache-Control: no-cache`:
/// the rewritten page, scripts, style sheets and locale scripts) gets an `ETag` of its body, and a request that names it gets `304 Not Modified` without the body.</summary>
public static class FirstLoad
{
    static readonly Regex Sheet = new(@"(<link\b[^>]*?\srel=([""']?))stylesheet(?=\2[\s/>])", RegexOptions.ECMAScript | RegexOptions.IgnoreCase),
        Src = new(@"(<script\b[^>]*?\s)src=", RegexOptions.ECMAScript | RegexOptions.IgnoreCase);
    // scripts added with async=false run in the order they were added, while they download side by side. A `#loading` page may set `window.hrReady` (a promise) to hold them until it has what they read at their start (<see cref="Replay.Game"/> sets the in-game page's locale);
    // a menu page does not wait for it (an answer comes after the load would have ended): the language is fixed for the game's run and the start's `#loading` page has already stored it
    const string Loader = "<script>(function(){function put(){var d=document;[].forEach.call(d.querySelectorAll(\"link[rel=hr-defer],script[data-hr-src]\"),function(o){var n=d.createElement(o.tagName);"
        + "if(o.tagName===\"LINK\"){n.rel=\"stylesheet\";n.href=o.getAttribute(\"href\")}else{n.async=false;n.src=o.getAttribute(\"data-hr-src\")}o.parentNode.replaceChild(n,o)})}"
        + "if(/^#loading/.test(location.hash))addEventListener(\"load\",function(){Promise.resolve(window.hrReady).then(function(){setTimeout(put)})});else document.addEventListener(\"DOMContentLoaded\",put)})()</script>";

    public static Reply Apply(Req r, Reply reply)
    {
        if (reply.Status != 200 || r.Method != "GET") return reply;
        if (r.Path == "/client") reply = Defer(reply);
        if (!reply.Headers.Any(h => h.Name.Equals("Cache-Control", StringComparison.OrdinalIgnoreCase) && h.Value == "no-cache")) return reply;
        var tag = "\"" + Convert.ToHexStringLower(SHA256.HashData(reply.Body), 0, 12) + "\"";
        List<(string Name, string Value)> headers = [.. reply.Headers, ("ETag", tag)];
        return r.Header("If-None-Match")?.Split(',', StringSplitOptions.TrimEntries).Any(t => t == tag || t == "W/" + tag) == true  // weak comparison: a proxy may weaken the tag
            ? new(304, headers, [], reply.Source) : reply with { Headers = headers };
    }

    /// <summary>The page with its style sheets and scripts added back by the loader (after its load on a `#loading` page, before its load ends on the others); as it was when it has no `</head>` for the loader or nothing to defer.</summary>
    static Reply Defer(Reply reply)
    {
        var was = Encoding.Latin1.GetString(reply.Body);  // Latin1 keeps every byte of the rest of the page as it was
        var page = Src.Replace(Sheet.Replace(was, "${1}hr-defer"), "${1}data-hr-src=");
        var head = page.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return page == was || head < 0 ? reply : reply with { Body = Encoding.Latin1.GetBytes(page.Insert(head, Loader)), Source = "patch" };
    }
}
