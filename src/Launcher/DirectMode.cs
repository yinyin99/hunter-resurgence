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
public sealed class DirectMode(Prefs prefs, Action save, string version, string? canonical, Func<bool> kitSetUp, Func<string, string?>? sha = null, Func<DateTimeOffset>? now = null, Func<bool>? hostsBlock = null,
    ILogger? log = null, Func<Task<bool>>? read = null)
{
    /// <summary>The exit code of a game that could not connect to its server.</summary>
    public const int CouldNotConnect = 16002;
    /// <summary>How long a failed direct start sends the next starts to the player kit.</summary>
    public static readonly TimeSpan FailedKept = TimeSpan.FromHours(24);
    /// <summary>How long a repeated failure (a second one with no direct session over <see cref="Lasting"/> in between) sends them to the kit.</summary>
    public static readonly TimeSpan RepeatedKept = TimeSpan.FromDays(7);
    /// <summary>A direct session longer than this proves the direct connection works: it clears a failure.</summary>
    public static readonly TimeSpan Lasting = TimeSpan.FromMinutes(5);

    DateTimeOffset Now => now?.Invoke() ?? DateTimeOffset.UtcNow;

    /// <summary>The name the server announced last (kept in launcher.json, so a server that does not answer leaves it as it was) when it is a name the game can be pointed at (<see cref="HostPatch.Valid"/>); null: off, or malformed.</summary>
    public string? Announced => prefs.DirectHost is { } h && HostPatch.Valid(h) ? h : null;

    /// <summary>The malformed name last logged: each is logged once.</summary>
    string? warned;

    /// <summary>The player kit is set up on this PC.</summary>
    public bool KitSetUp => kitSetUp();

    /// <summary>A direct start turns the game's crash reporter off (<see cref="LauncherBridge.NoCrashReports"/>): without the hosts block its reports, with the player's id, would go to the original third-party service.</summary>
    public bool CrashReporterOff => hostsBlock?.Invoke() != true;

    /// <summary>The server's answer to <c>GET /stats/game</c>: its <c>direct_host</c>, null when the answer has none (the switch is off).</summary>
    public void Announce(string? host)
    {
        if (host == prefs.DirectHost) return;
        prefs.DirectHost = host;
        save();
    }

    /// <summary>
    /// The connection of one start of <paramref name="exe"/>: the switch is read from the server once, now (<c>read</c>; when it does not answer the saved name is used), and the result holds for the whole start,
    /// whatever a later read says. Off the calling thread: the read and the exe's hash may take seconds.
    /// </summary>
    public Task<DirectPlan> PlanAsync(string exe) => Task.Run(async () =>
    {
        await ReachAsync();
        return KitReason(exe) is { } why ? new DirectPlan(null, why) : new DirectPlan(Announced, "the server announces it");
    });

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
    public string? KitReason(string exe) =>
        canonical is null ? "game_web_host is not set"
        : prefs.DirectHost is null ? "the server does not announce it"
        : Announced is null ? Malformed(prefs.DirectHost)
        : prefs.OldConnection ? "the player chose the old connection setup"
        : Failed() && kitSetUp() ? "the last direct start could not connect"
        : Sha(exe) != LogLock.Known.ExeSha256 ? "not the known exe"
        : null;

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
    /// A direct start's game has exited after <paramref name="ran"/>: the could-not-connect exit (<see cref="CouldNotConnect"/>) of a session under <see cref="Lasting"/>, early or not (the game's own connect and receive
    /// time-outs are 30 and 60 s), marks a failure (true). A session over <see cref="Lasting"/> clears one, whatever its exit.
    /// </summary>
    public bool Ended(int? code, TimeSpan ran)
    {
        if (ran > Lasting)
        {
            Clear();
            return false;
        }
        if (code != CouldNotConnect) return false;
        Fail();
        return true;
    }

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
        if (prefs.DirectFailed is null && prefs.DirectFailedLauncher is null && prefs.DirectFailedHost is null && prefs.DirectFailures == 0) return;
        (prefs.DirectFailed, prefs.DirectFailedLauncher, prefs.DirectFailedHost, prefs.DirectFailures) = (null, null, null, 0);
        save();
    }

    /// <summary>What the problem report says of the next start of <paramref name="exe"/>: the mode, why, the announced name and the exe's SHA-256.</summary>
    public Connection Describe(string exe) => KitReason(exe) is { } why ? new("kit", why, prefs.DirectHost, Sha(exe)) : new("direct", "the server announces it", Announced, Sha(exe));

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

/// <summary>The connection of one start (<see cref="DirectMode.PlanAsync"/>): <paramref name="Host"/> the name a direct start points the game at, null for a start with the player kit; <paramref name="Why"/> the reason.</summary>
public sealed record DirectPlan(string? Host, string Why);
