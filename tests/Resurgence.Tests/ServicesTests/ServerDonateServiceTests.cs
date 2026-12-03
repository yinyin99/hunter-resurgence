using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Services;

namespace Resurgence.Tests.ServicesTests;

public class ServerDonateServiceTests
{
    sealed class Fake(HttpStatusCode code, string body) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Cookie)> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.Method, request.RequestUri!.AbsolutePath, request.Headers.TryGetValues("Cookie", out var c) ? c.Single() : null));
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    static ServerDonateService Make(HttpMessageHandler handler, ServerCookie cookie) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://server.test:8080") }, cookie, NullLogger<ServerDonateService>.Instance);

    const string Body = """{"minHours":12,"seconds":43200,"btc":"bc1qexample0000000000000000","eth":null,"sol":"","ltc":null,"kofi":"https://ko-fi.test/a"}""";

    [Fact]
    public async Task TheSettingsAreTheWaysThatAreSetInTheOrderOfThePage()
    {
        var fake = new Fake(HttpStatusCode.OK, Body);
        var donation = await Make(fake, new ServerCookie { Value = "abc" }).GetAsync();

        Assert.Equal((12, 43200L), (donation!.MinHours, donation.Seconds));
        Assert.Equal([("btc", "bc1qexample0000000000000000"), ("kofi", "https://ko-fi.test/a")], donation.Ways.Select(w => (w.Id, w.Address)));
        Assert.Equal((HttpMethod.Get, "/account/donate", "hr_session=abc"), Assert.Single(fake.Seen));
    }

    // 11 h 59 min is below the threshold, 12 h is on it; 0 is off for everyone; a page with no way to donate has nothing to show
    [Theory]
    [InlineData(12, 11 * 3600 + 59 * 60, 1, false)]
    [InlineData(12, 12 * 3600, 1, true)]
    [InlineData(12, 100 * 3600, 1, true)]
    [InlineData(0, 100 * 3600, 1, false)]
    [InlineData(12, 100 * 3600, 0, false)]
    public void TheDonationOpensAtTheThresholdOnly(int minHours, long seconds, int ways, bool open) =>
        Assert.Equal(open, new Donation(minHours, seconds, [.. Enumerable.Range(0, ways).Select(_ => new DonateWay("btc", "x"))]).Open);

    [Fact]
    public async Task SignedOutOrWithoutAnAnswerThereIsNoDonation()
    {
        var none = new Fake(HttpStatusCode.OK, Body);
        Assert.Null(await Make(none, new ServerCookie()).GetAsync());
        Assert.Empty(none.Seen);
        Assert.Null(await Make(new Fake(HttpStatusCode.Unauthorized, """{"status":"signed_out"}"""), new ServerCookie { Value = "abc" }).GetAsync());
        Assert.Null(await Make(new Fake(HttpStatusCode.OK, "not json"), new ServerCookie { Value = "abc" }).GetAsync());
    }

    [Fact]
    public async Task TheAnswerIsKeptForAPlayerAndAskedAgainForAnother()
    {
        var fake = new Fake(HttpStatusCode.OK, Body);
        var cookie = new ServerCookie { Value = "abc" };
        var service = Make(fake, cookie);

        await service.GetAsync();
        await service.GetAsync();
        Assert.Single(fake.Seen);
        cookie.Value = "def";
        await service.GetAsync();
        Assert.Equal(["hr_session=abc", "hr_session=def"], fake.Seen.Select(s => s.Cookie));
    }
}
