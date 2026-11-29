using Microsoft.Extensions.Logging;

namespace Resurgence.Launcher;

/// <summary>
/// The direct connection (#654, docs/launcher.md#direct-connection), the only way the game reaches the community server: a start points the game at the public name the server announces (<see cref="HostPatch"/>),
/// or does not start. Decided at each start; one instance per launcher (<see cref="LauncherEnv.Direct"/>), the announced name kept in launcher.json.
/// </summary>
/// <param name="canonical">The name the game has built in (<c>game_web_host</c> of settings.json); null: no start.</param>
/// <param name="sha">The SHA-256 of an exe (lowercase hex, null when unreadable); default <see cref="LogLock.Sha256"/>, remembered by path, size and write time.</param>
/// <param name="log">Where a malformed announced name is logged (once per name).</param>
/// <param name="read">Asks the server now (<c>GET /stats/game</c>, a short time-out) and announces its <c>direct_host</c> (<see cref="Announce"/>); true when it answered. Null: nothing is asked, the saved name is used.</param>
public sealed class DirectMode(Prefs prefs, Action save, string? canonical, Func<string, string?>? sha = null, ILogger? log = null, Func<Task<bool>>? read = null)
{
    /// <summary>The exit code of a game that could not connect to its server.</summary>
    public const int CouldNotConnect = 16002;
    /// <summary>A direct session longer than this proves the direct connection works: a could-not-connect exit after it is no failure of the connection, and the old setup may go (<see cref="LegacyCleanup.Due"/>).</summary>
    public static readonly TimeSpan Lasting = TimeSpan.FromMinutes(5);

    /// <summary>The name the server announced last (kept in launcher.json, so a server that does not answer leaves it as it was) when it is a name the game can be pointed at (<see cref="HostPatch.Valid"/>); null: off, or malformed.</summary>
    public string? Announced => prefs.DirectHost is { } h && HostPatch.Valid(h) ? h : null;

    /// <summary>The malformed name last logged: each is logged once.</summary>
    string? warned;

    /// <summary>The server's answer to <c>GET /stats/game</c>: its <c>direct_host</c>, null when the answer has none (the switch is off).</summary>
    public void Announce(string? host)
    {
        if (host == prefs.DirectHost) return;
        prefs.DirectHost = host;
        save();
    }

    /// <summary>
    /// The plan of one start of <paramref name="exe"/>: the switch is read from the server once, now (<c>read</c>; when it does not answer the saved name is used), and the result holds for the whole start,
    /// whatever a later read says. Off the calling thread: the read and the exe's hash may take seconds.
    /// </summary>
    public Task<DirectPlan> PlanAsync(string exe) => Task.Run(async () =>
    {
        await ReachAsync();
        return Refusal(exe) is { } no ? new DirectPlan(null, no.Why, no.Key) : new DirectPlan(Announced, "the server announces it", null);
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

    /// <summary>Why the next start of <paramref name="exe"/> cannot be made, and the Strings key it fails with: the server announces no name for this launcher (<c>Launch.NoDirect</c>) or the exe is not the known one (<c>Launch.UnknownGame</c>); null: it starts.</summary>
    public (string Why, string Key)? Refusal(string exe) =>
        canonical is null ? ("game_web_host is not set", "Launch.NoDirect")
        : prefs.DirectHost is null ? ("the server does not announce it", "Launch.NoDirect")
        : Announced is null ? (Malformed(prefs.DirectHost), "Launch.NoDirect")
        : Sha(exe) != LogLock.Known.ExeSha256 ? ("not the known exe", "Launch.UnknownGame")
        : null;

    /// <summary>A name the game cannot be pointed at is no announcement: the starts fail, and the log says so once.</summary>
    string Malformed(string name)
    {
        if (warned != name) log?.LogWarning("The server announces a name for direct starts that is not a plain host name, the game cannot start: {Name}", name);
        warned = name;
        return "the announced name is not a plain host name";
    }

    /// <summary>A direct start's game has exited after <paramref name="ran"/>: true for the could-not-connect exit (<see cref="CouldNotConnect"/>) of a session under <see cref="Lasting"/>, early or not (the game's own connect and receive time-outs are 30 and 60 s).</summary>
    public static bool CouldNot(int? code, TimeSpan ran) => code == CouldNotConnect && ran <= Lasting;

    /// <summary>What the problem report says of the next start of <paramref name="exe"/>: the mode (direct, or none when it cannot start), why, the announced name and the exe's SHA-256.</summary>
    public Connection Describe(string exe) => Refusal(exe) is { } no ? new("none", no.Why, prefs.DirectHost, Sha(exe)) : new("direct", "the server announces it", Announced, Sha(exe));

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

/// <summary>The connection of the next start as the problem report tells it: <paramref name="Mode"/> direct or none (it cannot start), <paramref name="Why"/>, the name the server announced last and the exe's SHA-256.</summary>
public sealed record Connection(string Mode, string Why, string? Host, string? ExeSha256);

/// <summary>The plan of one start (<see cref="DirectMode.PlanAsync"/>): <paramref name="Host"/> the name the game is pointed at, or null when it cannot start: then <paramref name="Error"/> is the Strings key the start fails with; <paramref name="Why"/> the reason.</summary>
public sealed record DirectPlan(string? Host, string Why, string? Error);
