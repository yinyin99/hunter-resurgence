using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Web.Components;

namespace Resurgence.Tests.WebTests;

/// <summary>A public page's canonical and alternate links come back after an in-app navigation that follows a not-found page (docs/website.md#search-engines).</summary>
public class SeoLinksTests : UiContext
{
    [Fact]
    public void AfterANotFoundPageTheNextNavigationGetsItsLinksAgain()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/help");
        var head = Render<HeadOutlet>();
        var links = Render<SeoLinks>();
        head.WaitForAssertion(() => Assert.NotEmpty(head.FindAll("link[rel=alternate]")));

        nav.NotFound();
        head.WaitForAssertion(() => Assert.Empty(head.FindAll("link[rel=canonical], link[rel=alternate]")));

        nav.NavigateTo("http://localhost/help?page=2&ref=news");
        links.Render(p => p.Add(c => c.Route, new RouteData(typeof(SeoLinks), new Dictionary<string, object?>())));  // the router passes the new page
        head.WaitForAssertion(() => Assert.Equal("http://localhost/help?page=2", head.Find("link[rel=canonical]").GetAttribute("href")));
        Assert.Contains(head.FindAll("link[rel=alternate]"), l => l.GetAttribute("hreflang") == "fr" && l.GetAttribute("href") == "http://localhost/help?page=2&lang=fr");
    }
}
