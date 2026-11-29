namespace Resurgence.Services;

/// <summary>One game start the launcher watched.</summary>
/// <param name="WindowSeen">A visible top-level window of the game was seen while it ran.</param>
/// <param name="QuitCleanly">The game's log shows it reached a hunt and quit (WM_CLOSE, or the game's own exit event with no lost connection before it); null when the log could not be read (or the run was not short).</param>
/// <param name="Mode">"steam" or "nosteam": how the launcher started it; null when it did not say (older records).</param>
/// <param name="Connection">"direct" (the game pointed at the server's public name); null for a game the launcher did not start, and "kit" (the player kit of older launchers) in older records.</param>
/// <param name="HostPatch">The host patch's result: "applied", "refused: &lt;why&gt;" (the start failed), or null when none was tried.</param>
public sealed record GameRun(DateTimeOffset Start, TimeSpan Ran, int? ExitCode, bool WindowSeen, string? Mode = null, bool? QuitCleanly = null, string? Connection = null, string? HostPatch = null)
{
    /// <summary>short, exitcode or nowindow when this run looks failed; null for a normal run.</summary>
    public string? Trigger => !WindowSeen ? "nowindow" : ExitCode is { } c && c != 0 ? "exitcode" : Ran < TimeSpan.FromSeconds(60) && QuitCleanly != true ? "short" : null;
}

/// <summary>A built problem report: the zip at <paramref name="Path"/>, the entries in it, what could not be read, its size and why it was made (manual, short, exitcode, nowindow or patch: a start the host patch refused, or of a copy of the game it does not know).</summary>
public sealed record ProblemReport(string Path, IReadOnlyList<string> Files, IReadOnlyList<string> Missing, long Bytes, string Trigger);

/// <param name="Error">A Strings text key; null when sent.</param>
public sealed record ReportSent(string? Reference, string? Error);
