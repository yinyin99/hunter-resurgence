using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Services;

namespace Resurgence.Tests.ServicesTests;

public class ServerMaintenanceServiceTests
{
    sealed class Fake(HttpStatusCode code, string body) : HttpMessageHandler
    {
        public List<string> Seen { get; } = [];
        public string? Host { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Host = request.Headers.Host;
            Seen.Add(request.RequestUri!.PathAndQuery);
            if (code == 0) throw new HttpRequestException("down");
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    static ServerMaintenanceService Make(HttpMessageHandler handler, string? host = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://server.test:8080") }, new ServerCookie { Host = host }, NullLogger<ServerMaintenanceService>.Instance);

    [Fact]
    public async Task TheAnnouncedTimeTheLengthAndTheNoteAreReadWithTheBrowsersHost()
    {
        var fake = new Fake(HttpStatusCode.OK, """{"at": 1795000000, "minutes": 20, "note": "New release"}""");
        var plan = await Make(fake, "play.example.test").GetAsync();

        Assert.Equal(["/maintenance"], fake.Seen);
        Assert.Equal("play.example.test", fake.Host);
        Assert.Equal(new PlannedMaintenance(DateTimeOffset.FromUnixTimeSeconds(1795000000), 20, "New release"), plan);
        Assert.Equal(new PlannedMaintenance(DateTimeOffset.FromUnixTimeSeconds(1795000000), null, null), await Make(new Fake(HttpStatusCode.OK, """{"at": 1795000000, "minutes": null, "note": ""}""")).GetAsync());
    }

    [Fact]
    public async Task NothingIsAnnouncedForAnEmptyAnswerOrWhenTheServerDoesNotAnswerWell()
    {
        Assert.Null(await Make(new Fake(HttpStatusCode.OK, "{}")).GetAsync());
        Assert.Null(await Make(new Fake(HttpStatusCode.InternalServerError, """{"at": 1795000000}""")).GetAsync());
        Assert.Null(await Make(new Fake(HttpStatusCode.OK, "not json")).GetAsync());
        Assert.Null(await Make(new Fake(HttpStatusCode.OK, """{"at": 99999999999999999}""")).GetAsync());
        Assert.Null(await Make(new Fake(0, "")).GetAsync());
    }

    [Fact]
    public void OnlyTheLastFiveMinutesBeforeTheTimeAreSoonAndNothingIsPendingAfterIt()
    {
        var at = new DateTimeOffset(2031, 3, 10, 11, 5, 0, TimeSpan.Zero);
        var plan = new PlannedMaintenance(at, null, null);
        Assert.Equal([false, true, true, false], new[] { at.AddMinutes(-6), at.AddMinutes(-5), at.AddSeconds(-1), at }.Select(plan.IsSoon));
        Assert.Equal([true, true, false], new[] { at.AddHours(-1), at.AddSeconds(-1), at }.Select(plan.Pending));
    }
}
