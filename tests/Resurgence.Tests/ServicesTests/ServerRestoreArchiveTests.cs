using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Services;

namespace Resurgence.Tests.ServicesTests;

/// <summary>The old-profile claim of <see cref="ServerRestoreService"/>: the status of the claim box, the lookup of an old name and the claim itself.</summary>
public class ServerRestoreArchiveTests
{
    const string Found = """{"found": true, "handle": "OldHunter", "hunterscore": 1234, "items": 40, "trophies": 12, "lodges": 3, "skills": true, "statistics": true, "achievements": false, "nameFree": true}""";

    static ServerRestoreService Make(HttpClient http, string? session = "abc") =>
        new(http, new ServerCookie { Value = session, Host = "site.test" }, NullLogger<ServerRestoreService>.Instance);

    [Fact]
    public async Task TheStatusShowsWhetherTheClaimBoxIsOnAndTheAccountsOwnClaim()
    {
        var fake = new Canned(HttpStatusCode.OK, """{"enabled": true, "claimed": {"state": "waiting", "handle": "OldHunter", "ts": 1900000000}}""");

        var status = await Make(fake.Client()).ArchiveStatusAsync();

        Assert.Equal(new ArchiveStatus(true, new("waiting", "OldHunter", 1900000000)), status);
        Assert.Equal((HttpMethod.Get, "/account/archive", "hr_session=abc", true), (fake.Requests[0].Method, fake.Requests[0].Path, fake.Requests[0].Cookie, fake.Requests[0].Marked));
    }

    [Fact]
    public async Task TheStatusIsNullSignedOutOrWithoutAUsableAnswer()
    {
        var fake = new Canned(HttpStatusCode.OK, """{"enabled": true}""");
        Assert.Null(await Make(fake.Client(), session: null).ArchiveStatusAsync());
        Assert.Empty(fake.Requests);
        Assert.Null(await Make(new Canned(HttpStatusCode.InternalServerError, "{}").Client()).ArchiveStatusAsync());
        Assert.Null(await Make(new Canned(HttpStatusCode.OK, "not json").Client()).ArchiveStatusAsync());
        Assert.Null(await Make(new Down().Client()).ArchiveStatusAsync());
    }

    [Fact]
    public async Task AnOldNameIsLookedUpEscapedAndTheProfileIsWhatAClaimWouldRestore()
    {
        var fake = new Canned(HttpStatusCode.OK, Found);

        var find = await Make(fake.Client()).FindArchivedAsync("Old Hunter&x");

        Assert.Equal(new ArchiveFind("found", new("OldHunter", 1234, 40, 12, 3, true, true, false, true)), find);
        Assert.Equal("/account/archive?name=Old%20Hunter%26x", fake.Requests[0].PathAndQuery);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"found": false}""", "notfound")]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", "limit")]
    [InlineData(HttpStatusCode.InternalServerError, "{}", "unavailable")]
    [InlineData(HttpStatusCode.OK, "not json", "unavailable")]
    [InlineData(HttpStatusCode.OK, "null", "unavailable")]
    public async Task TheLookupMapsEachAnswerToItsStatus(HttpStatusCode code, string body, string status) =>
        Assert.Equal(new ArchiveFind(status), await Make(new Canned(code, body).Client()).FindArchivedAsync("OldHunter"));

    [Fact]
    public async Task TheLookupOfADownServerIsUnavailable() =>
        Assert.Equal(new ArchiveFind("unavailable"), await Make(new Down().Client()).FindArchivedAsync("OldHunter"));

    [Theory]
    [InlineData(true, "old_name=1")]
    [InlineData(false, "old_name=0")]
    public async Task AClaimPostsTheOldNameTheChoiceOfNameAndTheConfirmation(bool useOldName, string flag)
    {
        var fake = new Canned(HttpStatusCode.OK, """{"status": "review", "message": "An operator will check it."}""");

        var result = await Make(fake.Client()).ClaimArchivedAsync("Old Hunter", useOldName);

        Assert.Equal(new RestoreResult("review", "An operator will check it."), result);
        var seen = Assert.Single(fake.Requests);
        Assert.Equal((HttpMethod.Post, "/account/archive/claim", true, $"name=Old+Hunter&{flag}&confirm=overwrite"), (seen.Method, seen.Path, seen.Marked, seen.Body));
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, """{"status": "refused", "message": "Not yours."}""", "refused", "Not yours.")]
    [InlineData(HttpStatusCode.OK, """{"status": "restored"}""", "restored", "")]
    [InlineData(HttpStatusCode.Unauthorized, "{}", "signed_out", "Sign in first.")]
    [InlineData(HttpStatusCode.InternalServerError, "oops", "unavailable", "The server did not answer.")]
    public async Task AClaimsAnswerIsTheServersOrMappedFromTheStatus(HttpStatusCode code, string body, string status, string message) =>
        Assert.Equal(new RestoreResult(status, message), await Make(new Canned(code, body).Client()).ClaimArchivedAsync("OldHunter", true));

    [Fact]
    public async Task AClaimOfADownServerIsUnavailable() =>
        Assert.Equal(new RestoreResult("unavailable", "The server did not answer."), await Make(new Down().Client()).ClaimArchivedAsync("OldHunter", false));

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AnOldProfileIsFoundAndClaimedThroughARealServer()
    {
        var claimed = false;
        (int, string) Claim()
        {
            claimed = true;
            return (200, """{"status": "review", "message": "Received."}""");
        }
        using var server = new Loopback(r => (r.Method.Method, r.Path) switch
        {
            ("GET", "/account/archive") when r.PathAndQuery.EndsWith("?name=OldHunter", StringComparison.Ordinal) => (200, Found),
            ("GET", "/account/archive") => (200, $$"""{"enabled": true, "claimed": {{(claimed ? """{"state": "waiting", "handle": "OldHunter", "ts": 5}""" : "null")}}}"""),
            ("POST", "/account/archive/claim") when r.Marked => Claim(),
            _ => (404, "{}"),
        });
        var service = Make(server.Client());

        Assert.Null((await service.ArchiveStatusAsync())!.Claimed);
        Assert.Equal("found", (await service.FindArchivedAsync("OldHunter")).Status);
        Assert.Equal("review", (await service.ClaimArchivedAsync("OldHunter", true)).Status);
        Assert.Equal("waiting", (await service.ArchiveStatusAsync())!.Claimed!.State);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DeletingTheAccountThroughARealServerSendsTheConfirmationAndDropsTheSession()
    {
        var cookie = new ServerCookie { Value = "abc" };
        using var server = new Loopback(r => r.Path == "/account/delete" && r.Body == "confirm=delete" && r.Marked ? (200, "{}") : (400, "{}"));

        Assert.True(await new ServerRestoreService(server.Client(), cookie, NullLogger<ServerRestoreService>.Instance).DeleteAsync());

        Assert.Null(cookie.Value);
    }
}
