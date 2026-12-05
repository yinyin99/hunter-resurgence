using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Replay;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The log line of every trophy shot `POST /account/shots` does not accept (#1445). It swaps `Console.Out`, so it is in `ProcessState` and apart from <see cref="LocalShotTests"/>, whose tests stay parallel.</summary>
[Collection("ProcessState")]
[Trait("Category", "Integration")]
public class LocalShotLogTests : StateTestBase, IAsyncLifetime
{
    const long A = 2_000_000_101;
    const string Reserve = "Test Reserve", Secret = "my private holiday";
    static readonly DateTime Rabbit = new(2026, 11, 29, 17, 52, 1, DateTimeKind.Utc);
    static readonly JsonObject Cfg = new(HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test")))) { ["upload_min_free_bytes"] = 0L };
    Loopback server = null!;
    string cookie = "";

    public async ValueTask InitializeAsync()
    {
        state = new State(Db, Py.DumpBytes(Fixtures.CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false) { ShotFreeBytes = () => long.MaxValue };
        state.CreateAccount(A, "alpha", "76561190000000001");
        var table = new HarTable();
        table.Entries[new("POST", "gameserver.test", Replay.CONNECT, null)] = new Hit(2, "", 200, [], "{}"u8.ToArray());
        server = await Loopback.StartAsync(new Game(table, Cfg, state, tmp), tmp);
        cookie = state.Store.CreateWebSession(A, TimeSpan.FromDays(1));
    }

    protected override ValueTask StopServersAsync() => server.DisposeAsync();

    static string Name(string reserve = Reserve) => $"{Rabbit.AddHours(1):yyyy-MM-dd HHmm} - {reserve} - Test Rabbit (1.0).jpg";

    HttpRequestMessage Request(string name, HttpContent body, string? session = null, bool own = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "http://web.test/account/shots?name=" + Uri.EscapeDataString(name)) { Content = body };
        request.Headers.Add("Cookie", "hr_session=" + (session ?? cookie));
        if (own) request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    async Task<int> Post(string name, byte[] body, string? session = null, bool own = true, bool chunked = false)
    {
        using var request = Request(name, new ByteArrayContent(body), session, own);
        request.Headers.TransferEncodingChunked = chunked;
        using var response = await server.Http.SendAsync(request);
        return (int)response.StatusCode;
    }

    /// <summary>The server's console lines while <paramref name="act"/> runs.</summary>
    static async Task<List<string>> Logged(Func<Task> act)
    {
        var (old, output) = (Console.Out, new StringWriter());
        Console.SetOut(output);
        try { await act(); }
        finally { Console.SetOut(old); }
        return [.. output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'))];
    }

    [Fact]
    public async Task TestEachRefusedFileIsOneLogLineWithItsReasonAndNeverItsNameAndAnAcceptedOneWritesNone()
    {
        var picture = LocalShotTests.Jpeg();
        var lines = await Logged(async () =>
        {
            Assert.Equal(200, await Post(Name(), picture));  // review
            Assert.Equal(200, await Post(Name(), picture));  // already
            Assert.Equal(400, await Post(Secret + ".jpg", LocalShotTests.Jpeg(fill: 2)));  // not a name of the game's
            Assert.Equal(400, await Post(Name(Secret), [1, 2, 3]));  // a name of the game's with the secret in it, a body that is not its picture
            Assert.Equal(400, await Post(Name(), LocalShotTests.Jpeg(fill: 3), own: false));  // not from a page of ours
            Assert.Equal(401, await Post(Name(), picture, session: "nope"));  // signed out: no account to name
            Assert.Equal(400, await Post(Name(), picture, session: "nope", own: false));
        });
        Assert.Equal(
        [
            $"shot of account {A}: invalid: The file name is not a trophy shot's: `date time - reserve - animal (score).jpg`.",
            $"shot of account {A}: invalid: It is not a trophy shot picture of the game.",
            $"shot of account {A}: invalid: This request is not from a page of this server.",
        ], lines);
        Assert.DoesNotContain(lines, l => l.Contains(Secret) || l.Contains("Test Rabbit"));
    }

    [Fact]
    public async Task TestABodyOverTheCapIsOneLogLineWhetherItHasALengthOrIsChunked()
    {
        var lines = await Logged(async () =>
        {
            Assert.Equal(413, await Post(Name(), new byte[State.ShotMaxBytes + 1]));  // refused by its length, before it is read
            Assert.Equal(413, await Post(Name(), new byte[State.ShotMaxBytes + 1], chunked: true));  // no length: cut while read
        });
        Assert.Equal(Enumerable.Repeat($"shot of account {A}: too_large: A trophy shot is at most {State.ShotMaxBytes >> 20} MB.", 2), lines);
    }
}
