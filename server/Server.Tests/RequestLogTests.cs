using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json.Nodes;
using Resurgence.Server;

namespace Resurgence.Server.Tests;

[Collection("ProcessState")]  // ConsoleOf swaps the process-wide Console.Out, which every server's log lines go to
public class RequestLogTests : IDisposable
{
    static readonly JsonObject Cfg = new(Replay.HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));
    readonly string tmp = Directory.CreateTempSubdirectory("reqlog").FullName;
    public void Dispose() => Fixtures.DeleteDir(tmp);

    static readonly (string, string) Form = ("Content-Type", "application/x-www-form-urlencoded");

    [Fact]
    public async Task TestAMissIsLoggedByKeysOnlyAndSwaggerOriginsAreNot()
    {
        await using var server = await Loopback.StartAsync(new Replay.Game(new Replay.HarTable(), Cfg, null, Path.Combine(tmp, "mirror")), tmp);
        await server.SendAsync("POST", "api.test", "/v1/Nope/nope?b=2&a=1", [Form], "z=secret&y=1"u8.ToArray());
        await server.SendAsync("POST", "api.test", "/v1/Nope/nope", [Form, ("Origin", "http://localhost")], "z=secret&y=1"u8.ToArray());
        var text = File.ReadAllText(Path.Combine(tmp, "misses.jsonl"));
        var line = JsonNode.Parse(Assert.Single(text.Split('\n', StringSplitOptions.RemoveEmptyEntries)))!;
        Fixtures.Eq("""["a", "b"]""", line["query_keys"]);
        Fixtures.Eq("""["y", "z"]""", line["body_keys"]);
        Fixtures.Eq("12", line["bytes"]);
        Assert.DoesNotContain("secret", text);
    }

    [Fact]
    public async Task TestTelemetryBodiesAreCutAt64Kilobytes()
    {
        await using var server = await Loopback.StartAsync(new Replay.Game(new Replay.HarTable(), Cfg, null, Path.Combine(tmp, "mirror")), tmp);
        await server.SendAsync("POST", "telemetry.test", "/collect", [], new byte[100 * 1024].Select(_ => (byte)'a').ToArray());
        var line = JsonNode.Parse(File.ReadAllLines(Path.Combine(tmp, "telemetry.jsonl")).Single())!;
        Assert.Equal(65536, ((string)line["body"]!).Length);
    }

    static string ConsoleOf(Reply reply, string path, string? direct = null)
    {
        var (old, output) = (Console.Out, new StringWriter());
        Console.SetOut(output);
        try
        {
            new RequestLog(console: true, null).Write(new Req("GET", "signup.test", path, "", _ => null, [], false, DirectHost: direct), reply);
            return output.ToString();
        }
        finally
        {
            Console.SetOut(old);
        }
    }

    static Reply R(int status, string body) => new(status, [], Encoding.ASCII.GetBytes(body), "state");

    [Fact]
    public void TestThePendingSignInPollIsNotPrintedButTheOthersAre()
    {
        Assert.Equal("", ConsoleOf(R(200, """{"status":"pending"}"""), "/auth/link/abc"));
        Assert.Single(ConsoleOf(R(200, """{"status":"ok"}"""), "/auth/link/abc").Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Single(ConsoleOf(R(404, """{"status":"expired"}"""), "/auth/link/abc").Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    class FailingBody : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => throw new IOException("cut");
    }

    /// <summary>What a connect's console line says once <see cref="Reply.ExecuteAsync"/> has written the reply (to <paramref name="body"/>, a stream that may fail); no line before it, none for another path.</summary>
    static async Task<string> SentConsoleOf(Reply reply, string path = Replay.CONNECT, string? direct = null, Stream? body = null, string? contentEncoding = null)
    {
        var (old, output) = (Console.Out, new StringWriter());
        Console.SetOut(output);
        try
        {
            var ctx = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(new RequestLog(console: true, null)).BuildServiceProvider() };
            ctx.Request.Method = "POST";
            ctx.Request.Host = new("signup.test");
            ctx.Request.Path = path;
            ctx.Features.GetRequiredFeature<IHttpRequestFeature>().RawTarget = path;
            ctx.Response.Body = body ?? new MemoryStream();
            if (direct is not null)
                ctx.Items[DirectHost.Key] = new DirectHost("signup.test", direct);
            if (contentEncoding is not null)
                reply.Headers.Add(("Content-Encoding", contentEncoding));
            try { await reply.ExecuteAsync(ctx); }
            catch (IOException) { }
            return output.ToString();
        }
        finally
        {
            Console.SetOut(old);
        }
    }

    [Fact]
    public async Task TestAConnectIsOneLineAfterItsReplyWasWrittenWithWhatWasSent()
    {
        var line = Assert.Single((await SentConsoleOf(new(200, Replay.Json(), "{\"err\": 0}"u8.ToArray(), "state"))).Split('\n', StringSplitOptions.RemoveEmptyEntries)).TrimEnd();
        Assert.Matches($@"\Astate  200 POST signup\.test{Regex.Escape(Replay.CONNECT)} 10 bytes, type application/json, encoding none, transfer content-length 10, \d+ ms, starts \{{""err"": 0\}}\z", line);
        Assert.DoesNotContain("via", line);  // the canonical name: the hosts file or the forwarder
        Assert.Equal("state  200 POST signup.test/v1/heartbeat", (await SentConsoleOf(new(200, [], "{}"u8.ToArray(), "state"), "/v1/heartbeat")).TrimEnd());
    }

    [Fact]
    public async Task TestAConnectLineNamesTheDirectHostTheEncodingAndAFailedWrite()
    {
        var direct = await SentConsoleOf(new(200, Replay.Json(), "{}"u8.ToArray(), "state"), direct: "play.site.test");
        Assert.Matches(@" 2 bytes, .*, \d+ ms via play\.site\.test, starts \{\}\s*\z", direct);
        Assert.Contains("encoding gzip,", await SentConsoleOf(new(200, Replay.Json(), "{}"u8.ToArray(), "state"), contentEncoding: "gzip"));
        var failed = await SentConsoleOf(new(200, Replay.Json(), "{}"u8.ToArray(), "state"), body: new FailingBody());
        Assert.Matches(@" ms, write failed: IOException, starts \{\}\s*\z", failed);
    }

    [Fact]
    public void TestAConnectThatThrewIsLoggedAsAnEmpty500AndTheFirstBytesAreEscaped()
    {
        var (old, output) = (Console.Out, new StringWriter());
        Console.SetOut(output);
        try
        {
            new RequestLog(console: true, null).ConnectFailed(new("POST", "signup.test", Replay.CONNECT, "", _ => null, [], false, DirectHost: "play.site.test"), new InvalidOperationException("database is locked"), TimeSpan.FromSeconds(5));
        }
        finally
        {
            Console.SetOut(old);
        }
        Assert.Equal($"error  500 POST signup.test{Replay.CONNECT} 0 bytes, no reply, 5000 ms via play.site.test, InvalidOperationException: database is locked", output.ToString().TrimEnd());
        Assert.Equal(@"{\x1f\x8b\\\r\n\t\xe9", RequestLog.FirstBytes([(byte)'{', 0x1f, 0x8b, (byte)'\\', 13, 10, 9, 0xe9]));
        Assert.Equal(32, RequestLog.FirstBytes(new byte[100].Select(_ => (byte)'a').ToArray()).Length);
    }

    [Fact]
    public void TestARequestToTheDirectHostNamesIt()
    {
        Assert.Equal("state  200 GET signup.test/v1/heartbeat via play.site.test", ConsoleOf(R(200, "{}"), "/v1/heartbeat", "play.site.test").TrimEnd());
    }
}
