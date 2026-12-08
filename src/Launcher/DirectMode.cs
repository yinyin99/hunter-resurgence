using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;

namespace Resurgence.Launcher;

/// <summary>
/// The direct connection (#654, docs/launcher.md#direct-connection): whether a start points the game at the public name the server announces (<see cref="HostPatch"/>) or uses the player kit (hosts block,
/// certificate, forwarder) as before. Decided at each start; one instance per launcher (<see cref="LauncherEnv.Direct"/>), its state in launcher.json.
/// </summary>
/// <param name="version">The launcher's version: a failure marked by another version does not count (an update may have fixed it).</param>
/// <param name="canonical">The name the game has built in (<c>game_web_host</c> of settings.json); null: no direct start.</param>
/// <param name="kitSetUp">The player kit is set up on this PC: the fallback exists.</param>
/// <param name="sha">The SHA-256 of an exe (lowercase hex, null when unreadable); default <see cref="LogLock.Sha256"/>, remembered by path, size and write time.</param>
/// <param name="now">This PC's time; a test passes its own.</param>
/// <param name="hostsBlock">The player kit's hosts block is in place (<see cref="LauncherKit.HostsInPlace"/>): a direct start then keeps the game's crash reporter, whose reports reach the community server through the forwarder. Null: not in place.</param>
/// <param name="log">Where a malformed announced name is logged (once per name).</param>
/// <param name="read">Asks the server now (<c>GET /stats/game</c>, a short time-out) and announces its <c>direct_host</c> (<see cref="Announce"/>); true when it answered. Null: nothing is asked, the saved name is used.</param>
/// <param name="probe">The pre-flight: asks the announced name itself (<see cref="ProbeAsync"/>). Null: none, the name counts as reachable.</param>
/// <param name="preflightWithin">How long a start waits for each of the pre-flight's two asks (3 s, then 5 s); a later answer counts as unreachable.</param>
public sealed class DirectMode(Prefs prefs, Action save, string version, string? canonical, Func<bool> kitSetUp, Func<string, string?>? sha = null, Func<DateTimeOffset>? now = null, Func<bool>? hostsBlock = null,
    ILogger? log = null, Func<Task<bool>>? read = null, Func<string, Task<Preflight>>? probe = null, TimeSpan? preflightWithin = null)
{
    /// <summary>The exit code of a game that could not connect to its server.</summary>
    public const int CouldNotConnect = 16002;
    /// <summary>How long a failed direct start sends the next starts to the player kit.</summary>
    public static readonly TimeSpan FailedKept = TimeSpan.FromHours(24);
    /// <summary>How long a repeated failure (a second one with no direct session over <see cref="Lasting"/> in between) sends them to the kit.</summary>
    public static readonly TimeSpan RepeatedKept = TimeSpan.FromDays(7);
    /// <summary>A direct session longer than this proves the direct connection works: it clears a failure.</summary>
    public static readonly TimeSpan Lasting = TimeSpan.FromMinutes(5);
    /// <summary>The game's own connect time-out: a connect request without an answer in a session shorter than this is no failure yet.</summary>
    public static readonly TimeSpan ConnectWait = TimeSpan.FromSeconds(30);
    /// <summary>The reason of a start that uses the player kit because the pre-flight could not reach the announced name.</summary>
    public const string Unreachable = "the direct host cannot be reached from this PC";

    DateTimeOffset Now => now?.Invoke() ?? DateTimeOffset.UtcNow;

    /// <summary>The name the server announced last (kept in launcher.json, so a server that does not answer leaves it as it was) when it is a name the game can be pointed at (<see cref="HostPatch.Valid"/>); null: off, or malformed.</summary>
    public string? Announced => prefs.DirectHost is { } h && HostPatch.Valid(h) ? h : null;

    /// <summary>The malformed name last logged: each is logged once.</summary>
    string? warned;

    /// <summary>The last verdict of this launcher session, for the log when the old connection box changes.</summary>
    DirectVerdict? last;

    /// <summary>The Game settings were saved with the old connection box <paramref name="on"/> (<see cref="Prefs.OldConnection"/> is already set), it was <paramref name="was"/> before: a box left ticked is kept for this version, and (<see cref="KitReason"/> clears the box once when the version changes); a change is logged with the last direct verdict.</summary>
    public void OldConnectionSaved(bool was, bool on)
    {
        prefs.OldConnectionVersion = on ? version : null;
        if (was != on) log?.LogInformation("The old connection setup box was {Change} (launcher {Version}, last direct verdict: {Verdict})", on ? "ticked" : "cleared", version, last is null ? "none yet" : $"{last.Text}, {last.Evidence}");
    }

    /// <summary>The player kit is set up on this PC.</summary>
    public bool KitSetUp => kitSetUp();

    /// <summary>A direct start turns the game's crash reporter off (<see cref="LauncherBridge.NoCrashReports"/>): without the hosts block its reports, with the player's id, would go to the original third-party service.</summary>
    public bool CrashReporterOff => hostsBlock?.Invoke() != true;

    /// <summary>The server's answer to <c>GET /stats/game</c>: its <c>direct_host</c>, null when the answer has none (the switch is off), and its <c>compression</c>, false only when the answer turns the decompression patch off.</summary>
    public void Announce(string? host, bool compression = true)
    {
        if (host == prefs.DirectHost && compression == prefs.Compression) return;
        (prefs.DirectHost, prefs.Compression) = (host, compression);
        save();
    }

    /// <summary>
    /// The connection of one start of <paramref name="exe"/>: the switch is read from the server once, now (<c>read</c>; when it does not answer the saved name is used), and the result holds for the whole start,
    /// whatever a later read says. With <paramref name="preflight"/> the pre-flight (<c>probe</c>) asks the saved name at the same time. With the kit set up the plan waits for it (the name the read announces is asked after it when
    /// that differs): when it cannot reach the name, the start uses the kit (<see cref="Unreachable"/>, no failure mark). Without the kit the start stays direct whatever it says (the game may get through where the launcher did not),
    /// so the plan never waits for it beyond the read: its result is kept only when it is already there. The dashboard's view asks no pre-flight. Off the calling thread: the read and the exe's hash may take seconds.
    /// </summary>
    public Task<DirectPlan> PlanAsync(string exe, bool preflight = true) => Task.Run(async () =>
    {
        var asked = Announced;
        var probing = asked is null || !preflight ? null : PreflightAsync(asked);
        await ReachAsync();
        if (KitReason(exe) is { } why) return new DirectPlan(null, why);
        var host = Announced!;
        if (!kitSetUp()) return new DirectPlan(host, "the server announces it", asked == host && probing is { IsCompleted: true } done ? (await done)?.Text : null);
        if (!preflight) return new DirectPlan(host, "the server announces it");
        var reach = await (asked == host ? probing! : PreflightAsync(host));
        if (reach?.Reachable != false) return new DirectPlan(host, "the server announces it", reach?.Text);
        log?.LogWarning("The direct host cannot be reached from this PC ({Preflight}): this start uses the old connection setup", reach.Text);
        return new DirectPlan(null, Unreachable, reach.Text);
    });

    /// <summary>The pre-flight of <paramref name="host"/> within <c>preflightWithin</c> (3 s); null without a probe. A time-out asks once more (5 s): the first request after the launcher opens pays for the name lookup and a new connection. Never throws: a failure or a late answer is unreachable.</summary>
    async Task<Preflight?> PreflightAsync(string host)
    {
        if (probe is null) return null;
        var reach = await AskAsync(host, preflightWithin ?? TimeSpan.FromSeconds(3));
        if (reach is not { Reachable: false, TimedOut: true }) return reach;
        log?.LogInformation("The pre-flight timed out, asking once more");
        return await AskAsync(host, preflightWithin ?? TimeSpan.FromSeconds(5));
    }

    async Task<Preflight> AskAsync(string host, TimeSpan within)
    {
        try { return await probe!(host).WaitAsync(within); }
        catch (TimeoutException e) { return new(false, Failure(e), true); }
        catch (Exception e) when (e is not OutOfMemoryException) { return new(false, Failure(e)); }
    }

    static readonly HttpClient Head = new(ProbeHandler()) { Timeout = TimeSpan.FromSeconds(5) };

    internal static readonly HttpRequestOptionsKey<string> ChainKey = new("tls-chain");

    /// <summary>The pre-flight's handler: no redirect followed, and a certificate that fails validation is described on the request (<see cref="Validate"/>).</summary>
    internal static HttpClientHandler ProbeHandler() => new() { AllowAutoRedirect = false, ServerCertificateCustomValidationCallback = Validate };

    /// <summary>
    /// The default validation (it passes only with no policy errors), exactly as strict as without a callback. A failed one is first written to the request (<paramref name="request"/>) for the report:
    /// the <see cref="SslPolicyErrors"/> and, for each element of the chain the PC built, the common name and organization of its subject and issuer (never the rest of the names), thumbprint (with colons: a bare hash would pass for a
    /// credential in the report's scrub), validity and status flags. Nothing else. The names are the server's, or whoever answered's: free text, so line breaks and other control characters become spaces and the text is cut short
    /// (a name <see cref="NameMax"/> characters, an element <see cref="ElementMax"/>, the whole <see cref="ChainMax"/>).
    /// </summary>
    internal static bool Validate(HttpRequestMessage request, X509Certificate2? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (errors != SslPolicyErrors.None)
            request.Options.Set(ChainKey, Cut($"TLS {errors}; chain: " + (chain is null ? "none" : string.Join("; ", chain.ChainElements.Select((e, i) => Cut(
                $"[{i}] subject {Name(e.Certificate.SubjectName)} | issuer {Name(e.Certificate.IssuerName)} | thumbprint {BitConverter.ToString(e.Certificate.GetCertHash()).Replace('-', ':')}"
                + $" | valid {e.Certificate.NotBefore.ToUniversalTime():yyyy-MM-dd} to {e.Certificate.NotAfter.ToUniversalTime():yyyy-MM-dd} | status "
                + (e.ChainElementStatus.Length == 0 ? "none" : string.Join(",", e.ChainElementStatus.Select(s => s.Status))), ElementMax)))), ChainMax));
        return errors == SslPolicyErrors.None;
    }

    internal const int NameMax = 100, ElementMax = 600, ChainMax = 2000;

    /// <summary>A name as <c>CN=…, O=…</c> (the parts it has), control, line-break and format characters replaced by spaces, each part cut at <see cref="NameMax"/>; <c>none</c> without either.</summary>
    static string Name(X500DistinguishedName name)
    {
        string? Part(string oid) => name.EnumerateRelativeDistinguishedNames().Where(r => !r.HasMultipleElements && r.GetSingleElementType().Value == oid).Select(r => r.GetSingleElementValue()).FirstOrDefault();
        var parts = new[] { ("CN", Part("2.5.4.3")), ("O", Part("2.5.4.10")) }.Where(p => p.Item2 is not null).Select(p => $"{p.Item1}={Cut(p.Item2!, NameMax)}").ToList();
        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }

    /// <summary><paramref name="text"/> with every control, line-separator and format character a space, and at most <paramref name="max"/> characters (a cut one ends in <c>...</c>).</summary>
    static string Cut(string text, int max)
    {
        var clean = string.Create(text.Length, text, (span, t) =>
        {
            for (var i = 0; i < t.Length; i++)
                span[i] = char.GetUnicodeCategory(t[i]) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator or System.Globalization.UnicodeCategory.Format ? ' ' : t[i];
        });
        return clean.Length > max ? clean[..max] + "..." : clean;
    }

    /// <summary>The real pre-flight: <c>HEAD https://&lt;host&gt;/client</c>, no redirect followed. Any HTTP status is reachable; a name, connect or TLS failure (or no answer within the time-out, which the pre-flight asks again once) is not; a failed certificate comes with the chain the PC received (<see cref="Validate"/>).</summary>
    public static Task<Preflight> ProbeAsync(string host) => ProbeAsync(Head, host);

    internal static async Task<Preflight> ProbeAsync(HttpClient http, string host)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, $"https://{host}/client");
        try
        {
            using var reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            return new(true, $"HTTP {(int)reply.StatusCode}");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return new(false, Failure(e) + (request.Options.TryGetValue(ChainKey, out var tls) ? "; " + tls : ""), e is OperationCanceledException);
        }
    }

    /// <summary>
    /// What failed, for the report: the exception types from the outside in, the <see cref="HttpRequestError"/>, the Windows socket error (10061: refused, 11001: no such name) or the TLS error, unsigned as the exit codes are (2148074277: untrusted root).
    /// Never the messages: they hold host names and addresses.
    /// </summary>
    internal static string Failure(Exception e)
    {
        var parts = new List<string>();
        for (var x = e; x is not null; x = x.InnerException)
            parts.Add(x switch
            {
                HttpRequestException { HttpRequestError: not HttpRequestError.Unknown } h => $"{nameof(HttpRequestException)}({h.HttpRequestError})",
                System.Net.Sockets.SocketException s => $"{nameof(System.Net.Sockets.SocketException)} {s.ErrorCode}",
                System.ComponentModel.Win32Exception w => $"{x.GetType().Name} {(uint)w.NativeErrorCode}",
                _ => x.GetType().Name,
            });
        return string.Join("/", parts);
    }

    /// <summary>Asks the server now (<c>read</c>); true when it answered, or when there is nothing to ask. Never throws.</summary>
    public async Task<bool> ReachAsync()
    {
        if (read is null) return true;
        try { return await read(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log?.LogWarning(e, "The server's switch for direct starts could not be read");
            return false;
        }
    }

    /// <summary>Why the next start of <paramref name="exe"/> uses the player kit; null: it starts directly.</summary>
    public string? KitReason(string exe)
    {
        ClearStaleOldConnection();
        return canonical is null ? "game_web_host is not set"
            : prefs.DirectHost is null ? "the server does not announce it"
            : Announced is null ? Malformed(prefs.DirectHost)
            : prefs.OldConnection ? "the player chose the old connection setup"
            : Failed() && kitSetUp() ? "the last direct start could not connect"
            : Sha(exe) != LogLock.Known.ExeSha256 ? "not the known exe"
            : null;
    }

    /// <summary>The old connection box set by another launcher version (or by none that recorded it) is cleared, once and with a log line: an update may have fixed what it worked around, and a player can tick it again.</summary>
    void ClearStaleOldConnection()
    {
        if (!prefs.OldConnection || prefs.OldConnectionVersion == version) return;
        log?.LogInformation("The old connection setup box was ticked under launcher {Was}: cleared for {Version}", prefs.OldConnectionVersion ?? "an older version", version);
        (prefs.OldConnection, prefs.OldConnectionVersion) = (false, null);
        save();
    }

    /// <summary>A name the game cannot be pointed at is no announcement: the starts use the player kit, and the log says so once.</summary>
    string Malformed(string name)
    {
        if (warned != name) log?.LogWarning("The server announces a name for direct starts that is not a plain host name, the starts use the old connection setup: {Name}", name);
        warned = name;
        return "the announced name is not a plain host name";
    }

    /// <summary>
    /// A direct start failed: the next starts use the player kit when it is set up, for <see cref="FailedKept"/>, or <see cref="RepeatedKept"/> when it failed before with no direct session over <see cref="Lasting"/> in between;
    /// a launcher update, a direct session over <see cref="Lasting"/> or another announced name ends it at once.
    /// </summary>
    public void Fail()
    {
        prefs.DirectFailures = prefs.DirectFailedLauncher == version && prefs.DirectFailedHost == Announced ? prefs.DirectFailures + 1 : 1;
        (prefs.DirectFailed, prefs.DirectFailedLauncher, prefs.DirectFailedHost) = (Now, version, Announced);
        save();
    }

    /// <summary>
    /// Whether a direct session connected. Not connected needs evidence that the game tried. The game's connect answer in the netlog of this start (<see cref="GameLog.Connect(string, DateTimeOffset)"/>) decides first: 200 is connected;
    /// the server's own answers, 401 (a launch token expired, unknown or banned) and 500 to 599 (the server is down or deploying), prove the direct connection works: unknown; another status (0: no reply) is not connected.
    /// Without an answer line, the game's connect result read from its memory (<see cref="GameConnect"/>) with status 0 and an error is not connected; so is the could-not-connect exit (<see cref="CouldNotConnect"/>) of a session
    /// under <see cref="Lasting"/> (the game's own connect and receive time-outs are 30 and 60 s), even when the read says 200: something on the PC (a security program that scans HTTPS) can answer the game in the server's
    /// place with a reply it cannot use. Then a read of 200 is connected, also with a connect request without an answer (the game's threads can lose the answer line); without a read, that request is not connected in a
    /// session from <see cref="ConnectWait"/> (the game's connect time-out) to <see cref="Lasting"/>: a shorter one may be a game that was closed or quit while it waited. An exit of a game that could not start (<see cref="StartUp"/>) is never not connected, and anything else (no netlog, no connect line, a long session whose answer line was lost)
    /// is unknown (null): counted as connected, the exit's own cause decides what the player is told.
    /// A connect that waited the game's whole receive time-out and led to nothing (<paramref name="replyCut"/>, <see cref="GameLog.ReplyCut(string)"/>) is not connected when the netlog has an answer line: 200 (the reply started and did not arrive) or 0: <see cref="DirectVerdict.Cut"/>, #1118. A connect with no answer line keeps its own verdict below (a wait of 60 s or more with no answer may be a closed game or a dead server).
    /// With 0 the game's memory read must be missing, 200 or 12002 (timed out): a connect-phase error (12029, 12007, 12175) keeps its own verdict below.
    /// </summary>
    public static DirectVerdict Verdict((bool Asked, int? Status)? netlog, int? code, TimeSpan ran, ConnectResult? read = null, bool replyCut = false) =>
        code is { } c && StartUp(c) ? new(null, $"exit code {(uint)c}, the game did not start")
        : replyCut && netlog is (true, 0 or 200) && (netlog?.Status == 200 || read is null or { Status: 200 } or { Error: 12002 })
            ? new(false, $"reply cut (netlog status {netlog!.Value.Status}): the connect waited the game's 60 s receive time-out and nothing followed it", true)
        : netlog is (true, 200) ? new(true, "netlog status 200")
        : netlog is (true, { } answer) && answer is 401 or (>= 500 and <= 599) ? new(null, $"netlog status {answer}, the server's own answer")
        : netlog is (true, { } s) ? new(false, $"netlog status {s}")
        : read is { Status: 0, Error: not 0 } r ? new(false, "game memory " + r.Text)
        : code == CouldNotConnect && ran <= Lasting ? new(false, $"exit code {CouldNotConnect}" + (read is { Status: 200 } ? " (game memory status 200)" : ""))
        : read is { Status: 200 } ? new(true, "game memory status 200")
        : netlog is (true, null) ? (ran < ConnectWait ? new(null, "netlog connect without answer, under 30 seconds") : ran <= Lasting ? new(false, "netlog connect without answer") : new(null, "netlog connect without answer, over 5 minutes"))
        : new(null, "none");

    /// <summary>The exit of a game that never reached the network: Windows app control blocked it, a DLL or a DLL's function is missing, or Steam is missing.</summary>
    static bool StartUp(int code) => code is LauncherBridge.Blocked or LauncherBridge.DllNotFound or LauncherBridge.EntryPointNotFound or LauncherBridge.SteamMissing;

    /// <summary>
    /// A direct start's game has exited after <paramref name="ran"/>: one that did not connect (<see cref="Verdict"/>) marks a failure, whatever its exit and however long it ran (a cut reply, <see cref="DirectVerdict.Cut"/>, marks nothing); any other session over <see cref="Lasting"/> clears one.
    /// The first 12007 (name not resolved) of a start whose pre-flight (<paramref name="preflight"/>, <see cref="Preflight.Text"/>) had reached the name marks nothing: the name was found a moment before, so it is a one-off of this PC's
    /// resolver; the start is still not connected (the old setup starts at once, as for any failure), but the next starts are direct. A second one within <see cref="FailedKept"/> marks it as any failure does.
    /// </summary>
    public DirectVerdict Ended(int? code, TimeSpan ran, (bool Asked, int? Status)? netlog = null, ConnectResult? read = null, string? preflight = null, bool replyCut = false)
    {
        var verdict = last = Verdict(netlog, code, ran, read, replyCut);
        if (verdict.Connected == false && !verdict.Cut && !FirstNameLookup(read, preflight)) Fail(); // a cut reply marks nothing: the kit goes through the same CDN host (#1118)
        else if (ran > Lasting) Clear();
        return verdict;
    }

    /// <summary>A 12007 after a pre-flight that reached the name, the first one within <see cref="FailedKept"/> (it is recorded now).</summary>
    bool FirstNameLookup(ConnectResult? read, string? preflight)
    {
        if (read is not { Error: 12007 } || preflight?.StartsWith("reachable", StringComparison.Ordinal) != true) return false;
        if (prefs.DirectNameLookup is { } at && Now - at is var age && age >= TimeSpan.Zero && age < FailedKept) return false;
        prefs.DirectNameLookup = Now;
        save();
        log?.LogInformation("The direct start failed with 12007 (name not resolved) after a pre-flight that reached the name: the next starts stay direct unless it happens again within {Hours} hours", (int)FailedKept.TotalHours);
        return true;
    }

    /// <summary>The next starts use the player kit because of a failure: the mark holds and the kit is set up. False after a first 12007 (<see cref="Ended"/>), which marks nothing.</summary>
    public bool Holds => Failed() && kitSetUp();

    /// <summary>A failure holds now. A mark of another launcher version or for another announced name is cleared; a mark past its hold (or ahead of a clock set back) does not hold but is kept, so the next failure counts as a repeat.</summary>
    bool Failed()
    {
        if (prefs.DirectFailed is not { } at) return false;
        if (prefs.DirectFailedLauncher != version || prefs.DirectFailedHost != Announced)
        {
            Clear();
            return false;
        }
        var age = Now - at;
        return age >= TimeSpan.Zero && age < (prefs.DirectFailures >= 2 ? RepeatedKept : FailedKept);
    }

    void Clear()
    {
        if (prefs.DirectFailed is null && prefs.DirectFailedLauncher is null && prefs.DirectFailedHost is null && prefs.DirectFailures == 0 && prefs.DirectNameLookup is null) return;
        (prefs.DirectFailed, prefs.DirectFailedLauncher, prefs.DirectFailedHost, prefs.DirectFailures, prefs.DirectNameLookup) = (null, null, null, 0, null);
        save();
    }

    /// <summary>What the problem report says of the next start of <paramref name="exe"/>: the mode, why, the announced name and the exe's SHA-256.</summary>
    public Connection Describe(string exe) => KitReason(exe) is { } why ? new("kit", why, prefs.DirectHost, Sha(exe)) : new("direct", last is { Cut: true } ? "the server announces it, the last start's reply was cut" : "the server announces it", Announced, Sha(exe));

    sealed record Hashed(string Exe, long Length, DateTime Written, string? Sha);
    Hashed? hashed;

    string? Sha(string exe)
    {
        if (sha is not null) return sha(exe);
        var f = new FileInfo(exe);
        if (!f.Exists) return null;
        if (hashed is { } h && h.Exe == exe && h.Length == f.Length && h.Written == f.LastWriteTimeUtc) return h.Sha;
        var s = LogLock.Sha256(exe);
        hashed = new(exe, f.Length, f.LastWriteTimeUtc, s);
        return s;
    }
}

/// <summary>The connection of the next start as the problem report tells it: <paramref name="Mode"/> direct or kit, <paramref name="Why"/>, the name the server announced last and the exe's SHA-256.</summary>
public sealed record Connection(string Mode, string Why, string? Host, string? ExeSha256);

/// <summary>The connection of one start (<see cref="DirectMode.PlanAsync"/>): <paramref name="Host"/> the name a direct start points the game at, null for a start with the player kit; <paramref name="Why"/> the reason;
/// <paramref name="Preflight"/> the pre-flight's result (<see cref="Preflight.Text"/>), null when none was asked.</summary>
public sealed record DirectPlan(string? Host, string Why, string? Preflight = null);

/// <summary>The pre-flight's answer: the announced name is <paramref name="Reachable"/> from this PC; <paramref name="Detail"/> the HTTP status, or what failed (<see cref="DirectMode.Failure"/>); <paramref name="TimedOut"/> it failed by the time-out.</summary>
public sealed record Preflight(bool Reachable, string Detail, bool TimedOut = false)
{
    /// <summary>As runs.json records it: <c>reachable: HTTP 404</c>, <c>unreachable: HttpRequestException(NameResolutionError)/SocketException 11001</c>.</summary>
    public string Text => (Reachable ? "reachable: " : "unreachable: ") + Detail;
}

/// <summary>Whether a direct session connected (<see cref="DirectMode.Verdict"/>): true, false or null (unknown, counted as connected), and the <paramref name="Evidence"/> used; <paramref name="Cut"/> the reply was cut on its way to the game (#1118).</summary>
public sealed record DirectVerdict(bool? Connected, string Evidence, bool Cut = false)
{
    /// <summary>As runs.json records it: true, false or unknown.</summary>
    public string Text => Connected switch { true => "true", false => "false", null => "unknown" };
}
