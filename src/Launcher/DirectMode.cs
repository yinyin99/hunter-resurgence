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
public sealed class DirectMode(Prefs prefs, Action save, string version, string? canonical, Func<bool> kitSetUp, Func<string, string?>? sha = null, Func<DateTimeOffset>? now = null, Func<bool>? hostsBlock = null)
{
    /// <summary>The exit code of a game that could not connect to its server.</summary>
    public const int CouldNotConnect = 16002;
    /// <summary>How long a failed direct start sends the next starts to the player kit.</summary>
    public static readonly TimeSpan FailedKept = TimeSpan.FromHours(24);
    /// <summary>A direct session longer than this proves the direct connection works: it clears a failure.</summary>
    public static readonly TimeSpan Lasting = TimeSpan.FromMinutes(5);

    DateTimeOffset Now => now?.Invoke() ?? DateTimeOffset.UtcNow;

    /// <summary>The name the server announced last (kept in launcher.json, so a server that does not answer leaves it as it was); null: off.</summary>
    public string? Announced => prefs.DirectHost;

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

    /// <summary>Why the next start of <paramref name="exe"/> uses the player kit; null: it starts directly.</summary>
    public string? KitReason(string exe) =>
        canonical is null ? "game_web_host is not set"
        : Announced is null ? "the server does not announce it"
        : prefs.OldConnection ? "the player chose the old connection setup"
        : Failed() && kitSetUp() ? "the last direct start could not connect"
        : Sha(exe) != LogLock.Known.ExeSha256 ? "not the known exe"
        : null;

    /// <summary>A direct start failed: the next starts use the player kit when it is set up, for <see cref="FailedKept"/> or until a launcher update or a direct session over <see cref="Lasting"/>.</summary>
    public void Fail()
    {
        prefs.DirectFailed = Now;
        prefs.DirectFailedLauncher = version;
        save();
    }

    /// <summary>A direct start's game has exited after <paramref name="ran"/>: an early exit with <see cref="CouldNotConnect"/> marks a failure (true when the next start uses the player kit because of it), a session over <see cref="Lasting"/> clears one.</summary>
    public bool Ended(int? code, bool early, TimeSpan ran)
    {
        if (early && code == CouldNotConnect)
        {
            Fail();
            return kitSetUp();
        }
        if (ran > Lasting) Clear();
        return false;
    }

    bool Failed()
    {
        if (prefs.DirectFailed is { } at && prefs.DirectFailedLauncher == version && Now - at is var age && age >= TimeSpan.Zero && age < FailedKept) return true;
        Clear();
        return false;
    }

    void Clear()
    {
        if (prefs.DirectFailed is null && prefs.DirectFailedLauncher is null) return;
        (prefs.DirectFailed, prefs.DirectFailedLauncher) = (null, null);
        save();
    }

    /// <summary>What the problem report says of the next start of <paramref name="exe"/>: the mode, why, the announced name and the exe's SHA-256.</summary>
    public Connection Describe(string exe) => KitReason(exe) is { } why ? new("kit", why, Announced, Sha(exe)) : new("direct", "the server announces it", Announced, Sha(exe));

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
