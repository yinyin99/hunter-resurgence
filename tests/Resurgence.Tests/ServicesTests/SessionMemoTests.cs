using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Services;
using Resurgence.Services.Mocks;

namespace Resurgence.Tests.ServicesTests;

/// <summary>The 3 second memo of the session read (<see cref="ServerCookie.RememberSession"/>, #1290): it is the session of one cookie, and what changes the session forgets it.</summary>
public class SessionMemoTests
{
    const string Me = "/auth/me";

    static (ServerSessionService Session, ServerAccountService Account, ServerCookie Cookie, Canned Server) Make(string cookie = "abc")
    {
        // the server says who the cookie is by its value, and accepts every write
        var server = new Canned(r => r.Path == Me
            ? (HttpStatusCode.OK, $$"""{"userId": 1, "handle": "{{r.Cookie!["hr_session=".Length..]}}", "hunterscore": 5}""")
            : (HttpStatusCode.OK, """{"status": "ok", "applied": true}"""));
        var jar = new ServerCookie { Value = cookie };
        return (new ServerSessionService(server.Client(), jar, NullLogger<ServerSessionService>.Instance),
                new ServerAccountService(server.Client(), jar, new MockAccountService(), NullLogger<ServerAccountService>.Instance), jar, server);
    }

    static int Reads(Canned server) => server.Requests.Count(r => r.Path == Me);

    [Fact]
    public async Task AnotherCookieIsAnotherSessionEvenInsideTheWindow()
    {
        var (session, _, jar, server) = Make("first");
        Assert.Equal("first", (await session.CurrentAsync())!.Handle);
        jar.Value = "second";  // signed in as someone else a moment later
        Assert.Equal("second", (await session.CurrentAsync())!.Handle);
        Assert.Equal(2, Reads(server));
        jar.Value = "first";  // and back: the memo holds the last cookie's read only
        Assert.Equal("first", (await session.CurrentAsync())!.Handle);
        Assert.Equal(3, Reads(server));
    }

    [Fact]
    public async Task ASignOutIsNoSessionAtOnce()
    {
        var (session, _, _, server) = Make();
        Assert.NotNull(await session.CurrentAsync());
        await session.SignOutAsync();
        Assert.Null(await session.CurrentAsync());
    }

    [Theory]
    [InlineData("an avatar")]
    [InlineData("the units")]
    [InlineData("the time zone")]
    [InlineData("the name")]
    public async Task AChangeOfTheAccountMakesTheNextReadAskTheServer(string what)
    {
        Func<ServerAccountService, Task> change = what switch
        {
            "an avatar" => a => a.SetAvatarAsync("1000001"),
            "the units" => a => a.SetImperialAsync(true),
            "the time zone" => a => a.SetTimeZoneAsync("Europe/Paris"),
            _ => a => a.RenameAsync("Pine_Walker", false),
        };
        var (session, account, _, server) = Make();
        await session.CurrentAsync();
        await session.CurrentAsync();
        Assert.Equal(1, Reads(server));  // inside the window
        await change(account);
        await session.CurrentAsync();
        Assert.True(2 == Reads(server), $"the read after {what} was changed came from the memo");
    }

    [Fact]
    public async Task ARefusedChangeKeepsTheMemo()
    {
        var jar = new ServerCookie { Value = "abc" };
        var server = new Canned(r => r.Path == Me ? (HttpStatusCode.OK, """{"userId": 1, "handle": "Fox"}""") : (HttpStatusCode.InternalServerError, "{}"));
        var (session, account) = (new ServerSessionService(server.Client(), jar, NullLogger<ServerSessionService>.Instance),
                                  new ServerAccountService(server.Client(), jar, new MockAccountService(), NullLogger<ServerAccountService>.Instance));
        await session.CurrentAsync();
        Assert.False((await account.SetImperialAsync(true)).Ok);
        await session.CurrentAsync();
        Assert.Equal(1, Reads(server));
    }
}
