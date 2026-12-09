using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Services;

namespace Resurgence.Tests.ServicesTests;

public class ServerDailyLinksServiceTests
{
    sealed class Fake(HttpStatusCode code, string body) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Cookie, bool Own, string? Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.Method, request.RequestUri!.AbsolutePath, request.Headers.TryGetValues("Cookie", out var c) ? c.Single() : null, request.Headers.Contains("X-Requested-With"),
                request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));
            return new HttpResponseMessage(code) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        }
    }

    static ServerDailyLinksService Make(HttpMessageHandler handler, ServerCookie? cookie = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://server.test:8080") }, cookie ?? new ServerCookie { Value = "abc", Host = "site.example" }, NullLogger<ServerDailyLinksService>.Instance);

    const string Page = """
        {"links":[{"key":"profile","label":"My profile","url":"https://example.com/profile","reward":{"gm":50,"em":0,"items":[{"id":384,"name":"Shotgun","count":2}]},"claimed":true},
                  {"key":"site","label":"My site","url":"https://example.com/","reward":{"gm":50,"em":0,"items":[]},"claimed":false}],
         "resetAt":1796083200}
        """;

    [Fact]
    public async Task TheLinksAreTheServersWithTheSession()
    {
        var fake = new Fake(HttpStatusCode.OK, Page);
        var page = await Make(fake).GetAsync();

        Assert.Equal((HttpMethod.Get, "/account/daily-links", "hr_session=abc", false, null), Assert.Single(fake.Seen));
        Assert.NotNull(page);
        Assert.Equal(1796083200L, page.ResetAt);
        Assert.Equal([("profile", "https://example.com/profile", true), ("site", "https://example.com/", false)], page.Links.Select(l => (l.Key, l.Url, l.Claimed)));
        Assert.Equal((50, "Shotgun", 2), (page.Links[0].Reward.Gm, page.Links[0].Reward.Items![0].Name, page.Links[0].Reward.Items![0].Count));
    }

    [Fact]
    public async Task ThereAreNoLinksWithoutASessionOrAnAnswer()
    {
        var fake = new Fake(HttpStatusCode.OK, Page);
        Assert.Null(await Make(fake, new ServerCookie()).GetAsync());
        Assert.Empty(fake.Seen);
        Assert.Null(await Make(new Fake(HttpStatusCode.Unauthorized, "{}")).GetAsync());
        Assert.Null(await Make(new Fake(HttpStatusCode.OK, "<html>")).GetAsync());
    }

    [Fact]
    public async Task AClaimIsAPostOfTheKeyFromTheOwnPageAndNeverThrows()
    {
        var fake = new Fake(HttpStatusCode.OK, """{"url":"https://example.com/profile"}""");
        await Make(fake).ClaimAsync("profile");
        Assert.Equal((HttpMethod.Post, "/account/daily-links/claim", "hr_session=abc", true, """{"key":"profile"}"""), Assert.Single(fake.Seen));

        await Make(new Fake(HttpStatusCode.NotFound, "{}")).ClaimAsync("gone");
        await Make(new Fake(HttpStatusCode.OK, ""), new ServerCookie()).ClaimAsync("profile");
    }
}
