using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

public class ForwarderTests
{
    /// <summary>What the community server (a local test server) saw of one request.</summary>
    sealed record Seen(string Method, string Raw, Dictionary<string, string> Headers, byte[] Body);

    /// <summary>A local server that records each request and answers 207 with a fixed reply.</summary>
    sealed class Origin : IAsyncDisposable
    {
        readonly WebApplication app;
        public List<Seen> Log { get; }
        public Uri Url { get; }

        Origin(WebApplication app, List<Seen> log) => (this.app, Log, Url) = (app, log, new Uri(Forwarder.Addresses(app)[0]));

        public static async Task<Origin> Start()
        {
            var log = new List<Seen>();
            var b = WebApplication.CreateSlimBuilder();
            b.Logging.ClearProviders();
            b.WebHost.ConfigureKestrel(k =>
            {
                k.RequestHeaderEncodingSelector = _ => Encoding.Latin1;
                k.ResponseHeaderEncodingSelector = _ => Encoding.Latin1;
                k.Limits.MaxRequestBodySize = null;
                k.Listen(IPAddress.Loopback, 0);
            });
            var app = b.Build();
            app.Run(async ctx =>
            {
                using var ms = new MemoryStream();
                await ctx.Request.Body.CopyToAsync(ms);
                lock (log)
                    log.Add(new(ctx.Request.Method, ctx.Features.Get<IHttpRequestFeature>()!.RawTarget,
                        ctx.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase), ms.ToArray()));
                ctx.Response.Headers["Alt-Svc"] = "h3=\":443\"";
                if (ctx.Request.Path == "/nocontent") { ctx.Response.StatusCode = 204; return; }
                if (ctx.Request.Path == "/notmodified") { ctx.Response.StatusCode = 304; return; }
                if (ctx.Request.Path == "/redirect") { ctx.Response.StatusCode = 302; ctx.Response.Headers.Location = "/elsewhere?x=1"; return; }
                if (ctx.Request.Path == "/cookies")
                {
                    ctx.Response.Headers.Append("Set-Cookie", "a=1; Path=/; HttpOnly");
                    ctx.Response.Headers.Append("Set-Cookie", "b=2; Path=/");
                    return;
                }
                if (ctx.Request.Path == "/gzip")
                {
                    ctx.Response.Headers.ContentEncoding = "gzip";
                    await ctx.Response.Body.WriteAsync(Gzipped);
                    return;
                }
                if (ctx.Request.Path.StartsWithSegments("/x") && ctx.Request.Path.Value!.EndsWith("/connect", StringComparison.Ordinal)) // the other tests' "/connect" keeps the default reply
                {
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.Body.WriteAsync(ConnectBody); // no length: chunked, as behind a proxy
                    return;
                }
                ctx.Response.StatusCode = 207;
                ctx.Response.Headers["X-Reply"] = "r\u00E9ponse";
                ctx.Response.ContentType = "application/octet-stream";
                if (ctx.Request.Method != "HEAD") await ctx.Response.Body.WriteAsync(Reply);
            });
            await app.StartAsync();
            return new Origin(app, log);
        }

        public ValueTask DisposeAsync() => app.DisposeAsync();
    }

    static readonly byte[] Gzipped = Zip(Enumerable.Repeat((byte)'x', 3000).ToArray());

    static byte[] Zip(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var z = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(raw);
        return ms.ToArray();
    }

    static readonly byte[] Reply = Enumerable.Range(0, 70_000).Select(i => (byte)(i * 7)).ToArray();

    /// <summary>A connect reply that needs every escape of <see cref="Forwarder.FirstBytes"/> (CR, LF, tab, backslash, NUL, a byte over 0x7F, DEL), then 16 bytes that fill the first 32 and 48 that must not be logged.</summary>
    static readonly byte[] ConnectBody = Encoding.Latin1.GetBytes("{\"err\":0}\r\n\t\\\u0000\u00e9\u007f" + new string('A', 16) + new string('B', 48));

    static HttpClient Client(Action<SocketsHttpHandler>? tune = null)
    {
        var h = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false, RequestHeaderEncodingSelector = (_, _) => Encoding.Latin1, ResponseHeaderEncodingSelector = (_, _) => Encoding.Latin1 };
        tune?.Invoke(h);
        return new HttpClient(h);
    }

    static async Task<WebApplication> StartForwarder(Uri origin, X509Certificate2? tls = null, ILogger? log = null)
    {
        var app = Forwarder.Build(origin, tls, 0, 0, log);
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task RelaysMethodTargetQueryBodyAndHeadersUnchangedAndSetsTheGameHost()
    {
        await using var origin = await Origin.Start();
        await using var fwd = await StartForwarder(origin.Url);
        using var http = Client();
        var body = RandomNumberGenerator.GetBytes(200_000);
        var target = "/v1/Inventory/move?x=a%2Fb&y=%E2%82%AC&z=1&z=2";
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(Forwarder.Addresses(fwd)[0] + target)) { Content = new ByteArrayContent(body) };
        req.Headers.Host = "api.example.test";
        req.Headers.TryAddWithoutValidation("X-Custom", "caf\u00E9 \u00FF");
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer abc.def");
        req.Content.Headers.ContentType = new("application/x-custom");

        using var resp = await http.SendAsync(req);

        var seen = Assert.Single(origin.Log);
        Assert.Equal("POST", seen.Method);
        Assert.Equal(target, seen.Raw);
        Assert.Equal(body, seen.Body);
        Assert.Equal("caf\u00E9 \u00FF", seen.Headers["X-Custom"]);
        Assert.Equal("Bearer abc.def", seen.Headers["Authorization"]);
        Assert.Equal("application/x-custom", seen.Headers["Content-Type"]);
        Assert.Equal("api.example.test", seen.Headers["X-Game-Host"]);
        Assert.Equal($"{origin.Url.Host}:{origin.Url.Port}", seen.Headers["Host"]); // the game's Host is dropped, not forwarded
        // and the reply comes back unchanged
        Assert.Equal(HttpStatusCode.MultiStatus, resp.StatusCode);
        Assert.Equal("r\u00E9ponse", resp.Headers.GetValues("X-Reply").Single());
        Assert.Equal("application/octet-stream", resp.Content.Headers.ContentType!.ToString());
        Assert.Equal(Reply, await resp.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task KeepsTheRawTargetOfOddPaths()
    {
        await using var origin = await Origin.Start();
        await using var fwd = await StartForwarder(origin.Url);
        using var http = Client();
        foreach (var target in new[] { "/", "//double//slash?x=1", "/a/./b/../c?q=%zz&r=%2F", "/p%20q/%C3%A9?" })
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(Forwarder.Addresses(fwd)[0].TrimEnd('/') + target, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true }));
            using var resp = await http.SendAsync(req);
            Assert.Equal(target, origin.Log[^1].Raw);
        }
    }

    [Fact]
    public async Task RelaysAChunkedBodyAndAHeadWithoutBody()
    {
        await using var origin = await Origin.Start();
        await using var fwd = await StartForwarder(origin.Url);
        using var http = Client();
        var body = RandomNumberGenerator.GetBytes(50_000);
        using (var req = new HttpRequestMessage(HttpMethod.Put, new Uri(Forwarder.Addresses(fwd)[0] + "/up")) { Content = new StreamContent(new NoLengthStream(body)) })
        {
            req.Headers.TransferEncodingChunked = true;
            using var resp = await http.SendAsync(req);
            Assert.Equal(body, origin.Log[^1].Body);
        }
        using var head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, Forwarder.Addresses(fwd)[0] + "/h"));
        Assert.Equal(HttpStatusCode.MultiStatus, head.StatusCode);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task AChunkedReplyReachesTheGameWithContentLengthAndNoHopHeaders()
    {
        await using var origin = await Origin.Start(); // answers without a length: chunked
        await using var fwd = await StartForwarder(origin.Url);
        using var http = Client();
        using var resp = await http.GetAsync(Forwarder.Addresses(fwd)[0] + "/connect", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(Reply.Length, resp.Content.Headers.ContentLength);
        Assert.False(resp.Headers.TransferEncodingChunked ?? false);
        Assert.Equal(Reply, await resp.Content.ReadAsByteArrayAsync());
        Assert.False(resp.Headers.Contains("Alt-Svc"));
    }

    // #1052: what the game got of its connect is in launcher.log, the length and the first bytes only
    [Theory]
    [InlineData("/x/y/connect")]
    [InlineData("/x/z/connect")]
    public async Task TheConnectReplyIsLoggedWithItsStatusLengthAndFirstBytesOnly(string path)
    {
        await using var origin = await Origin.Start();
        var log = new GooseCallTests.Lines();
        await using var fwd = await StartForwarder(origin.Url, log: log);
        using var http = Client();
        foreach (var other in new[] { "/other", "/x/y/disconnect" })
            using (await http.GetAsync(Forwarder.Addresses(fwd)[0] + other)) { } // no other request is logged
        using var resp = await http.PostAsync(Forwarder.Addresses(fwd)[0] + path, new StringContent("{}"));
        Assert.Equal(ConnectBody, await resp.Content.ReadAsByteArrayAsync());
        Assert.Equal("""connect reply to the game: status 200, 80 bytes, starts {"err":0}\r\n\t\\\x00\xe9\x7fAAAAAAAAAAAAAAAA""", Assert.Single(log.Seen));
        Assert.Equal(LogLevel.Information, Assert.Single(log.Levels)); // the launcher's log drops anything below Information
    }

    [Theory]
    [InlineData("/nocontent", "204")]
    [InlineData("/notmodified", "304")]
    public async Task ABodylessAnswerKeepsTheConnectionUsable(string first, string status)
    {
        await using var origin = await Origin.Start();
        await using var fwd = await StartForwarder(origin.Url);
        var port = new Uri(Forwarder.Addresses(fwd)[0]).Port;
        // a raw socket: HttpClient would quietly retry a dropped connection on a new one
        using var tcp = new System.Net.Sockets.TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port);
        using var stream = tcp.GetStream();
        stream.ReadTimeout = 10_000;
        foreach (var path in new[] { first, "/connect" })
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: x.test\r\n\r\n"));
        var text = new StringBuilder();
        var buf = new byte[8192];
        while (!text.ToString().Contains("HTTP/1.1 207") && await stream.ReadAsync(buf) is var n and > 0)
            text.Append(Encoding.Latin1.GetString(buf, 0, n));
        Assert.StartsWith("HTTP/1.1 " + status, text.ToString());
        Assert.DoesNotContain("Content-Length", text.ToString()[..text.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal)], StringComparison.OrdinalIgnoreCase); // a 204/304 has no length of its own
        Assert.Contains("HTTP/1.1 207", text.ToString());
    }

    /// <summary>A forwarder whose server address nothing listens on, logging to <paramref name="log"/>.</summary>
    static async Task<WebApplication> StartUnreachable(GooseCallTests.Lines log)
    {
        var dead = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        dead.Start();
        var url = new Uri($"http://127.0.0.1:{((IPEndPoint)dead.LocalEndpoint).Port}");
        dead.Stop();
        return await StartForwarder(url, log: log);
    }

    [Fact]
    public async Task AnUnreachableServerIs502()
    {
        var log = new GooseCallTests.Lines();
        await using var fwd = await StartUnreachable(log);
        using var http = Client();
        using var resp = await http.GetAsync(Forwarder.Addresses(fwd)[0]);
        Assert.Equal(HttpStatusCode.BadGateway, resp.StatusCode);
        Assert.Contains(" not relayed (502): ", Assert.Single(log.Seen)); // the launcher's log is the only place a relay that failed shows
        Assert.Equal(LogLevel.Warning, Assert.Single(log.Levels));
    }

    // CodeQL cs/log-forging: a line break (or other control character) in the request must not start a second launcher.log entry; a literal backslash is doubled, so a path with a typed \r\n (backslash, r, backslash, n) does not look like a CRLF
    [Fact]
    public async Task ARequestWithLineBreaksIsLoggedAsOneLine()
    {
        var log = new GooseCallTests.Lines();
        await using var fwd = await StartUnreachable(log);
        using var http = Client();
        using var resp = await http.GetAsync(Forwarder.Addresses(fwd)[0] + "/a%0d%0aFORGED%01b/c%5Cr%5Cn");
        var line = Assert.Single(log.Seen);
        Assert.Contains(@"/a\r\nFORGED\x01b/c\\r\\n not relayed (502)", line);
        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\r', line);
    }

    /// <summary>A started listener on `ip` (port 0: a free one).</summary>
    static System.Net.Sockets.TcpListener Listen(IPAddress ip, int port = 0)
    {
        var l = new System.Net.Sockets.TcpListener(ip, port);
        l.Start();
        return l;
    }

    [Fact]
    public async Task FallsBackToIpv6WhenTheNameHasNoIpv4AddressOrItRefuses()
    {
        if (!System.Net.Sockets.Socket.OSSupportsIPv6) return;
        // only an IPv6 address: it is reached over IPv6 (a PC without IPv4)
        var v6 = Listen(IPAddress.IPv6Loopback);
        try
        {
            var accepted = v6.AcceptSocketAsync();
            await using (await Forwarder.ConnectIPv4First([IPAddress.IPv6Loopback], ((IPEndPoint)v6.LocalEndpoint).Port, default))
            using (var peer = await accepted) Assert.Equal(System.Net.Sockets.AddressFamily.InterNetworkV6, ((IPEndPoint)peer.RemoteEndPoint!).AddressFamily);
        }
        finally { v6.Stop(); }
        // the IPv4 address refuses (nothing listens): the IPv6 one is tried next
        var dead = Listen(IPAddress.Loopback);
        var port = ((IPEndPoint)dead.LocalEndpoint).Port;
        dead.Stop();
        System.Net.Sockets.TcpListener fallback;
        try { fallback = Listen(IPAddress.IPv6Loopback, port); }
        catch (System.Net.Sockets.SocketException) { return; }  // that port is taken on ::1
        try
        {
            var accepted = fallback.AcceptSocketAsync();
            await using (await Forwarder.ConnectIPv4First([IPAddress.Loopback, IPAddress.IPv6Loopback], port, default))
            using (await accepted) { }
        }
        finally { fallback.Stop(); }
    }

    [Fact]
    public async Task ResolvesANameAndKeepsTheIpv4ConnectionWhenBothFamiliesListen()
    {
        if (!System.Net.Sockets.Socket.OSSupportsIPv6) return;
        var v4 = Listen(IPAddress.Loopback);
        System.Net.Sockets.TcpListener v6;
        try { v6 = Listen(IPAddress.IPv6Loopback, ((IPEndPoint)v4.LocalEndpoint).Port); }
        catch (System.Net.Sockets.SocketException) { v4.Stop(); return; }  // that port is taken on ::1
        try
        {
            var first = v4.AcceptSocketAsync();
            await using (await Forwarder.ConnectIPv4First("localhost", ((IPEndPoint)v4.LocalEndpoint).Port, default))
            using (await first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)) { }
            Assert.False(v6.Pending());
        }
        finally { v4.Stop(); v6.Stop(); }
    }

    [Fact]
    public async Task AServerThatNoAddressReachesIsTheLastFailure()
    {
        var dead = Listen(IPAddress.Loopback);
        var port = ((IPEndPoint)dead.LocalEndpoint).Port;
        dead.Stop();
        await Assert.ThrowsAsync<System.Net.Sockets.SocketException>(async () => await Forwarder.ConnectIPv4First([IPAddress.Loopback], port, default));
        await Assert.ThrowsAsync<System.Net.Sockets.SocketException>(async () => await Forwarder.ConnectIPv4First([], port, default));
    }

    [Fact]
    public async Task AnswersOverTlsWithTheLeafOfTheLocalAuthority() =>
        await OverTls(HttpVersion.Version11, HttpVersionPolicy.RequestVersionExact, (resp, origin) =>
        {
            Assert.Equal(HttpStatusCode.MultiStatus, resp.StatusCode);
            Assert.Equal("api.example.test", origin.Log.Single().Headers["X-Game-Host"]);
        });

    // PL12: ALPN would move the game's browser to HTTP/2
    [Fact]
    public async Task AClientThatOffersHttp2StillGetsHttp11() =>
        await OverTls(HttpVersion.Version20, HttpVersionPolicy.RequestVersionOrLower, (resp, _) => Assert.Equal(HttpVersion.Version11, resp.Version));

    /// <summary>A forwarder with the leaf of a new local authority, loaded the way `run` loads it (public certificate plus the stored, non-exportable key), in front of a test origin.</summary>
    static async Task WithTls(Func<string, X509Certificate2, Origin, Task> test)
    {
        var names = new[] { "api.example.test" };
        var keyName = "hunter-resurgence-play-test-" + Guid.NewGuid().ToString("N");
        using var ca = Pki.NewCa(names, DateTimeOffset.UtcNow);
        using var key = Pki.NewLeafKey(keyName);
        using var pub = Pki.NewLeaf(ca, key, names, DateTimeOffset.UtcNow);
        try
        {
            using var leaf = Pki.WithKey(pub, keyName);
            await using var origin = await Origin.Start();
            await using var fwd = await StartForwarder(origin.Url, leaf);
            using var root = X509CertificateLoader.LoadCertificate(ca.RawData);
            await test(Forwarder.Addresses(fwd).Single(a => a.StartsWith("https")), root, origin);
        }
        finally
        {
            using var k = System.Security.Cryptography.CngKey.Open(keyName);
            k.Delete();
        }
    }

    static Task OverTls(Version version, HttpVersionPolicy policy, Action<HttpResponseMessage, Origin> check) =>
        WithTls(async (https, root, origin) =>
        {
            using var http = Client(h => h.SslOptions = new SslClientAuthenticationOptions
            {
                TargetHost = "api.example.test",
                RemoteCertificateValidationCallback = (_, cert, _, errors) =>
                {
                    if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch) || cert is null) return false;
                    using var chain = new X509Chain();
                    chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                    chain.ChainPolicy.CustomTrustStore.Add(root);
                    chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                    return chain.Build(new X509Certificate2(cert));
                },
            });
            using var req = new HttpRequestMessage(HttpMethod.Get, https + "/tls");
            req.Version = version;
            req.VersionPolicy = policy;
            req.Headers.Host = "api.example.test";
            using var resp = await http.SendAsync(req);
            check(resp, origin);
        });

    // a busy PC can make the game's browser slow to start its handshake; Kestrel's default 10 s limit would drop it (#514)
    // ForwarderTests passed in 40 full-suite runs, 4 at a time, on a loaded PC
    [Fact]
    public async Task ASlowStartingHandshakeIsNotDropped() =>
        await WithTls(async (https, _, _) =>
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, new Uri(https).Port);
            await Task.Delay(TimeSpan.FromSeconds(12));
            Assert.False(tcp.Client.Poll(0, System.Net.Sockets.SelectMode.SelectRead)); // readable without data means the server closed it
        });

    // PL11
    [Fact]
    public async Task ARedirectIsPassedOnWithItsLocationAndNotFollowed()
    {
        await using var origin = await Origin.Start();
        await using var fwd = await StartForwarder(origin.Url);
        using var http = Client();
        using var resp = await http.GetAsync(Forwarder.Addresses(fwd)[0] + "/redirect");
        Assert.Equal(HttpStatusCode.Found, resp.StatusCode);
        Assert.Equal("/elsewhere?x=1", resp.Headers.Location!.OriginalString);
        Assert.Equal("/redirect", Assert.Single(origin.Log).Raw);
    }

    [Fact]
    public async Task EverySetCookieOfTheOriginReachesTheGame()
    {
        await using var origin = await Origin.Start();
        await using var fwd = await StartForwarder(origin.Url);
        using var http = Client();
        using var resp = await http.GetAsync(Forwarder.Addresses(fwd)[0] + "/cookies");
        Assert.Equal(["a=1; Path=/; HttpOnly", "b=2; Path=/"], resp.Headers.GetValues("Set-Cookie"));
    }

    [Fact]
    public async Task AGzipReplyIsNotUnpacked()
    {
        await using var origin = await Origin.Start();
        await using var fwd = await StartForwarder(origin.Url);
        using var http = Client();
        using var resp = await http.GetAsync(Forwarder.Addresses(fwd)[0] + "/gzip");
        Assert.Equal(["gzip"], resp.Content.Headers.ContentEncoding);
        Assert.Equal(Gzipped, await resp.Content.ReadAsByteArrayAsync());
    }

    // PL13
    [Fact]
    public async Task APathInTheServerUrlPrefixesEveryRequest()
    {
        await using var origin = await Origin.Start();
        await using var fwd = await StartForwarder(new Uri(origin.Url, "/base/"));
        using var http = Client();
        using var resp = await http.GetAsync(Forwarder.Addresses(fwd)[0] + "/v1/x?q=1");
        Assert.Equal("/base/v1/x?q=1", Assert.Single(origin.Log).Raw);
    }

    [Fact]
    public async Task AGetWithAContentTypeAndNoBodyKeepsTheHeader()
    {
        await using var origin = await Origin.Start();
        await using var fwd = await StartForwarder(origin.Url);
        using var http = Client();
        using var req = new HttpRequestMessage(HttpMethod.Get, Forwarder.Addresses(fwd)[0] + "/ct") { Content = new ByteArrayContent([]) };
        req.Content.Headers.ContentType = new("text/x-test");
        using var resp = await http.SendAsync(req);
        Assert.Equal("text/x-test", Assert.Single(origin.Log).Headers["Content-Type"]);
    }

    /// <summary>A stream with no length: HttpClient sends it chunked.</summary>
    sealed class NoLengthStream(byte[] data) : Stream
    {
        readonly MemoryStream inner = new(data);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, 1000));
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
