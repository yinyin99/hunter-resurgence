namespace Resurgence.Services;

/// <summary>One game start the launcher watched.</summary>
/// <param name="WindowSeen">A visible top-level window of the game was seen while it ran.</param>
/// <param name="QuitCleanly">The game's log shows it reached a hunt and quit (WM_CLOSE, or the game's own exit event with no lost connection before it); null when the log could not be read (or the run was not short).</param>
/// <param name="Mode">"steam" or "nosteam": how the launcher started it; null when it did not say (older records).</param>
/// <param name="Connection">"direct" (the game pointed at the server's public name) or "kit" (the player kit); null in older records.</param>
/// <param name="HostPatch">The host patch's result: "applied", "refused: &lt;why&gt;" (a kit start after a refused direct one, or a direct start that could not start), or null when none was tried.</param>
/// <param name="CrashReporterOff">The game's crash reporter was turned off on its command line (a direct start without the player kit's hosts block); null in older records and for a game the launcher did not start.</param>
/// <param name="Connected">A direct session connected: "true", "false" or "unknown" (counted as connected); null for any other run.</param>
/// <param name="ConnectEvidence">What <paramref name="Connected"/> was decided from: "netlog status &lt;n&gt;", "netlog connect without answer" (", over 5 minutes" when unknown), "exit code 16002", "exit code &lt;n&gt;, the game did not start" or "none".</param>
/// <param name="Preflight">The start's pre-flight of the announced name: "reachable: HTTP &lt;n&gt;" or "unreachable: &lt;exception types and the Windows socket or TLS error&gt;"; null when none was asked.</param>
public sealed record GameRun(DateTimeOffset Start, TimeSpan Ran, int? ExitCode, bool WindowSeen, string? Mode = null, bool? QuitCleanly = null, string? Connection = null, string? HostPatch = null, bool? CrashReporterOff = null,
    string? Connected = null, string? ConnectEvidence = null, string? Preflight = null)
{
    /// <summary>short, exitcode or nowindow when this run looks failed; null for a normal run.</summary>
    public string? Trigger => !WindowSeen ? "nowindow" : ExitCode is { } c && c != 0 ? "exitcode" : Ran < TimeSpan.FromSeconds(60) && QuitCleanly != true ? "short" : null;
}

/// <summary>A built problem report: the zip at <paramref name="Path"/>, the entries in it, what could not be read, its size and why it was made (manual, short, exitcode, nowindow or patch: a direct start the host patch refused without the player kit to fall back on).</summary>
public sealed record ProblemReport(string Path, IReadOnlyList<string> Files, IReadOnlyList<string> Missing, long Bytes, string Trigger);

/// <param name="Error">A Strings text key; null when sent.</param>
public sealed record ReportSent(string? Reference, string? Error);
