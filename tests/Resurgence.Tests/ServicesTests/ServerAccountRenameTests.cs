using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Services;
using Resurgence.Services.Mocks;

namespace Resurgence.Tests.ServicesTests;

/// <summary>The player's own rename (<see cref="IAccountService.NameChangeAsync"/>, <see cref="IAccountService.RenameAsync"/>) against the community server's <c>/account/rename</c> (#1268).</summary>
public class ServerAccountRenameTests
{
    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            return answer(request);
        }
    }

    static ServerAccountService Make(HttpMessageHandler handler, string? session = "abc") =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://server.test:8080") }, new ServerCookie { Value = session, Host = "site.test" }, new MockAccountService(), NullLogger<ServerAccountService>.Instance);

    static HttpResponseMessage Json(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    [Fact]
    public async Task TheStateSaysTheHandleTheCooldownTheDateOfTheNextRenameAndWhatBlocksIt()
    {
        var fake = new Fake(_ => Json(HttpStatusCode.OK, """{"handle":"Fox","cooldownDays":30,"nextAt":1900000000,"blocked":"hunt","formerly":"Vixen"}"""));
        var state = await Make(fake).NameChangeAsync();
        Assert.Equal(new NameChange("Fox", 30, DateTimeOffset.FromUnixTimeSeconds(1900000000), "hunt", "Vixen"), state);
        var (request, _) = Assert.Single(fake.Seen);
        Assert.Equal(("/account/rename", "hr_session=abc"), (request.RequestUri!.AbsolutePath, request.Headers.GetValues("Cookie").Single()));
        Assert.Null((await Make(new Fake(_ => Json(HttpStatusCode.OK, """{"handle":"Fox","cooldownDays":30,"nextAt":null,"blocked":null,"formerly":null}"""))).NameChangeAsync())!.NextAt);  // the first rename: possible now
    }

    [Fact]
    public async Task WithoutASessionOrAnAnswerThereIsNoState()
    {
        var fake = new Fake(_ => Json(HttpStatusCode.OK, "{}"));
        Assert.Null(await Make(fake, session: null).NameChangeAsync());
        Assert.Equal("error", (await Make(fake, session: null).RenameAsync("Wolf", check: true)).Status);
        Assert.Empty(fake.Seen);  // the server is not asked
        Assert.Null(await Make(new Fake(_ => Json(HttpStatusCode.Unauthorized, """{"status":"signed_out"}"""))).NameChangeAsync());
        Assert.Null(await Make(new Fake(_ => throw new HttpRequestException("down"))).NameChangeAsync());
        Assert.Equal("error", (await Make(new Fake(_ => throw new HttpRequestException("down"))).RenameAsync("Wolf", check: false)).Status);
        Assert.Equal("error", (await Make(new Fake(_ => Json(HttpStatusCode.Unauthorized, """{"status":"signed_out"}"""))).RenameAsync("Wolf", check: false)).Status);
    }

    [Fact]
    public async Task ACheckIsAFormPostFromOurOwnPageThatChangesNothingAndRaisesNoEvent()
    {
        var fake = new Fake(_ => Json(HttpStatusCode.OK, """{"status":"ok","handle":"Wolf","applied":false}"""));
        var service = Make(fake);
        var changed = false;
        service.Changed += () => changed = true;
        Assert.Equal(new RenameOutcome("ok"), await service.RenameAsync("Wolf", check: true));
        var (request, body) = Assert.Single(fake.Seen);
        Assert.Equal((HttpMethod.Post, "/account/rename", "handle=Wolf&check=1"), (request.Method, request.RequestUri!.AbsolutePath, body));
        Assert.True(request.Headers.Contains("X-Requested-With"));
        Assert.False(changed);
    }

    [Fact]
    public async Task ARenameRaisesTheEventSoTheBarTakesTheNewHandleAndSaysWhenTheNextOneIsPossible()
    {
        var fake = new Fake(_ => Json(HttpStatusCode.OK, """{"status":"ok","handle":"Wolf","applied":true,"nextAt":1900000000}"""));
        var service = Make(fake);
        var changed = 0;
        service.Changed += () => changed++;
        var done = await service.RenameAsync("Wolf", check: false);
        Assert.Equal(new RenameOutcome("ok", null, true, DateTimeOffset.FromUnixTimeSeconds(1900000000)), done);
        Assert.Equal("handle=Wolf", Assert.Single(fake.Seen).Body);
        Assert.Equal(1, changed);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"status":"invalid"}""", "invalid")]
    [InlineData(HttpStatusCode.Conflict, """{"status":"taken"}""", "taken")]
    [InlineData(HttpStatusCode.Conflict, """{"status":"reserved"}""", "reserved")]
    [InlineData(HttpStatusCode.Conflict, """{"status":"hunt"}""", "hunt")]
    public async Task AReasonOfTheServerIsTheStatusAndNothingChanges(HttpStatusCode code, string reply, string status)
    {
        var service = Make(new Fake(_ => Json(code, reply)));
        var changed = false;
        service.Changed += () => changed = true;
        Assert.Equal(new RenameOutcome(status), await service.RenameAsync("Wolf", check: false));
        Assert.False(changed);
    }

    [Fact]
    public async Task ACooldownCarriesTheDateItEnds()
    {
        var service = Make(new Fake(_ => Json(HttpStatusCode.Conflict, """{"status":"cooldown","until":1900000000}""")));
        Assert.Equal(new RenameOutcome("cooldown", DateTimeOffset.FromUnixTimeSeconds(1900000000)), await service.RenameAsync("Wolf", check: true));
    }

    [Fact]
    public async Task TheMockRefusesLikeTheServerAndTheFirstRenameIsFreeThenOneEveryThirtyDays()
    {
        var mock = new MockAccountService();
        Assert.Equal(["invalid", "same", "taken", "reserved", "ok"], new[] { "x", "Hunter01", "taken1", "oldie", "Wolf" }.Select(n => mock.RenameAsync(n, check: true).Result.Status));
        Assert.Null((await mock.NameChangeAsync())!.NextAt);
        var done = await mock.RenameAsync("Wolf", check: false);
        Assert.True(done.Applied);
        var state = (await mock.NameChangeAsync())!;
        Assert.Equal(("Wolf", "Hunter01"), (state.Handle, state.Formerly));
        Assert.Equal("cooldown", (await mock.RenameAsync("Bear", check: true)).Status);
    }
}
