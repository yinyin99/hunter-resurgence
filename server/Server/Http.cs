// HTTP glue for the game hosts: the request as handlers see it (Req), the reply they build (Reply, written byte for
// byte) and the request log (one console line per request, the miss log).
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Features;

namespace Resurgence.Server;

/// <summary>A game request: method, lowercase host without port, raw path and query (not percent-decoded: recorded
/// replies are keyed by the raw URL), headers and body. Ip: the address it came from (a trusted proxy's `X-Forwarded-For` counts), null if unknown.
/// DirectHost: the name the client used when it was `game_direct_host` (Host is then `game_web_host`'s, or the host the path mapping moved it to; <see cref="Server.DirectHost"/>), else null.</summary>
public sealed record Req(string Method, string Host, string Path, string Query, Func<string, string?> Header, byte[] Body, bool IsHttps, string? Ip = null, string? DirectHost = null)
{
    public const string IpKey = "client_ip";

    /// <summary>The request of this context, read once (the body is buffered).</summary>
    public static async Task<Req> ReadAsync(HttpContext ctx)
    {
        if (ctx.Items[typeof(Req)] is Req read)
            return read;
        using var body = new MemoryStream();
        await ctx.Request.Body.CopyToAsync(body);
        var host = ctx.Request.Headers.Host.ToString().ToLowerInvariant();
        var colon = host.LastIndexOf(':');
        if (colon >= 0) host = host[..colon];
        var target = ctx.Features.Get<IHttpRequestFeature>()!.RawTarget;
        var hash = target.IndexOf('#');
        if (hash >= 0) target = target[..hash];
        var q = target.IndexOf('?');
        var headers = ctx.Request.Headers;
        var req = new Req(ctx.Request.Method, host, q < 0 ? target : target[..q], q < 0 ? "" : target[(q + 1)..],
                          k => headers.TryGetValue(k, out var v) && v.Count > 0 ? v[0] : null, body.ToArray(), ctx.Request.IsHttps, ctx.Items[IpKey] as string,
                          (ctx.Items[Server.DirectHost.Key] as Server.DirectHost)?.Name);
        ctx.Items[typeof(Req)] = req;
        return req;
    }

    /// <summary>The tokens this request carries, in the order to try them: the game server's `X-Hun-Session` header, the
    /// `Authorization: Bearer` JWT of the game API v2, and the `oauth_access_token` of a web API call (form body or
    /// query). Which one a call has depends on the host; the state resolves the first one it knows.</summary>
    public IEnumerable<string> Tokens()
    {
        if (Header("X-Hun-Session") is { Length: > 0 } session)
            yield return session;
        if (Header("Authorization") is { } auth && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && auth.Length > 7)
            yield return auth[7..].Trim();
        var form = Py.ParseQs(Query);
        if ((Header("Content-Type") ?? "").Contains("x-www-form-urlencoded"))
            foreach (var (k, v) in Py.ParseQs(Encoding.UTF8.GetString(Body)))
                if (!form.TryAdd(k, v))
                    form[k].AddRange(v);
        if (form.TryGetValue("oauth_access_token", out var tokens))
            foreach (var token in tokens)
                if (token.Length > 0)
                    yield return token;
    }
}

/// <summary>A game reply: status, headers in order, body, and where it came from (state, stub, har, patch, archive,
/// mirror, weak, sink, denied, miss, direct: the direct host's own) for the log, and a `Note` the log line ends with (null: none). 204 has no Content-Length; HEAD gets the headers only.</summary>
public sealed record Reply(int Status, List<(string Name, string Value)> Headers, byte[] Body, string Source, string? Note = null) : IResult
{
    public async Task ExecuteAsync(HttpContext ctx)
    {
        var req = await Req.ReadAsync(ctx);
        var reply = ctx.Items[DirectHost.Key] is DirectHost direct ? direct.Rewrite(this) : this;  // a reply to the direct host names it, never the canonical one
        ctx.RequestServices.GetRequiredService<RequestLog>().Write(req, reply);
        var response = ctx.Response;
        response.StatusCode = reply.Status;
        foreach (var (name, value) in reply.Headers)
            response.Headers.Append(name, value);
        // Swagger UI on localhost calls the game hosts cross-origin; the client never sends a localhost origin
        if (ServerApp.IsLocalOrigin(req.Header("Origin")) && !response.Headers.ContainsKey("Access-Control-Allow-Origin"))
            response.Headers.AccessControlAllowOrigin = req.Header("Origin");
        if (reply.Status == 204)
            return;
        response.ContentLength = reply.Body.Length;
        if (!HttpMethods.IsHead(req.Method))
            await response.Body.WriteAsync(reply.Body);
    }
}

/// <summary>"source status method host+path" per game request on the console, and per miss one miss-log line
/// (keys only, never values). Telemetry (the "sink" replies of the telemetry host) is kept whole, bodies cut at 64 KB, in
/// telemetry.jsonl: trackPlayerDeath's death_type and trackShoot's organ data are only there. crashHost: the one sink whose requests
/// are not kept there (they are the crash reports, kept per account by <see cref="CrashReports"/>); null: it is kept like the others.</summary>
public sealed class RequestLog(bool console, string? missesPath, string? telemetryPath = null, string? crashHost = null)
{
    readonly Lock gate = new();

    /// <summary>Every reply as it is written: as the handlers built it, named for the direct host when the request was (coverage and tests read these).</summary>
    public event Action<Req, Reply>? Replied;

    public void Write(Req r, Reply reply)
    {
        Replied?.Invoke(r, reply);
        // a pending sign-in poll comes about once a second: no console line (the poll that completes, and errors, still get one)
        var show = console && !(r.Path.StartsWith("/auth/link/", StringComparison.Ordinal) && reply.Status == 200 && Encoding.UTF8.GetString(reply.Body).Contains("pending"));
        JsonObject? line = null;
        if (reply.Source == "miss" && missesPath != null && !ServerApp.IsLocalOrigin(r.Header("Origin")))  // Swagger UI is not the client
            line = new JsonObject
            {
                ["t"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'+00:00'"),
                ["scheme"] = r.IsHttps ? "https" : "http",
                ["method"] = r.Method,
                ["host"] = r.Host,
                ["path"] = r.Path,
                ["query_keys"] = new JsonArray(Py.ParseQs(r.Query).Keys.Order(StringComparer.Ordinal).Select(k => (JsonNode?)k).ToArray()),
                ["body_keys"] = new JsonArray(Replay.BodyKeys(r.Header("Content-Type") ?? "", r.Body).Select(k => (JsonNode?)k).ToArray()),
                ["bytes"] = r.Body.Length,
                ["content_type"] = r.Header("Content-Type"),
            };
        JsonObject? tele = reply.Source == "sink" && telemetryPath != null && r.Host != crashHost
            ? new JsonObject
            {
                ["ts"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'+00:00'"),
                ["host"] = r.Host,
                ["method"] = r.Method,
                ["path"] = r.Path,
                ["body"] = Encoding.UTF8.GetString(r.Body, 0, Math.Min(r.Body.Length, 64 * 1024)),
            }
            : null;
        if (!show && line is null && tele is null)
            return;
        lock (gate)
        {
            if (show)
                Console.WriteLine($"{reply.Source,-6} {reply.Status} {r.Method} {r.Host}{r.Path}" + (r.Path == Replay.CONNECT ? $" {reply.Body.Length} bytes" : "")  // a connect's size: the game that cannot read its reply says so only as a parse failure (#1052)
                                  + (r.DirectHost is { } direct ? " via " + direct : "") + (reply.Note is { } note ? " " + note : ""));  // the game that reached the direct host, told apart from the forwarded one; the note: a route's own figure (the event panel's time)
            if (line != null)  // text mode: OS line ending
                File.AppendAllText(missesPath!, Py.Dumps(line) + Environment.NewLine, new UTF8Encoding(false));
            if (tele != null)
                File.AppendAllText(telemetryPath!, Py.Dumps(tele) + Environment.NewLine, new UTF8Encoding(false));
        }
    }

    /// <summary>The logged misses, oldest first; read under the log's lock so a miss being appended can't collide.</summary>
    public string[] Misses()
    {
        lock (gate)
            return missesPath is not null && File.Exists(missesPath) ? File.ReadAllLines(missesPath) : [];
    }
}
