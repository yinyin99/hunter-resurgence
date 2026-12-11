using Microsoft.Extensions.Logging;

namespace Resurgence.Launcher;

/// <summary>Reads the game's newest <c>*.netlog</c> to tell a quit from a failure, and whether a direct session connected. The client logs <c>CGameStateRun::OnEnter()</c> when a hunt starts (it has no state for the main menu) and <c>CGameStatePause::OnEnter()</c> for the pause.</summary>
static class GameLog
{
    /// <summary>The line the game's own Quit writes (the <c>exit_game</c> event, sent by the quit button and the in-game menu); it is not a window message, so a quit from the menu has no <c>WM_CLOSE</c>.</summary>
    const string ExitEvent = "CGame::m_ExitGameEvent";

    /// <summary>Lines that say the connection ended the session; a close or exit event after one is the player leaving a dead game, not a quit.</summary>
    static readonly string[] Dropped = ["CGameStateLostConnectionTo", "LOST CONNECTION DEBUG OnHostLostConnection", "LOST CONNECTION DEBUG OnKickPlayer", "Incompatible game versions"];

    /// <summary>True: the run reached <c>CGameStateRun</c> or <c>CGameStatePause</c> and then closed on <c>WM_CLOSE</c>/<c>WM_DESTROY</c>, or ended on <c>CGame::m_ExitGameEvent</c>, with none of <see cref="Dropped"/> before the closing line; false: it did not; null: no folder, no log written since <paramref name="since"/>, or it cannot be read.</summary>
    public static bool? QuitCleanly(string folder, DateTimeOffset since)
    {
        if (Read(folder, since) is not { } text) return null;
        bool reached = false, closed = false, dropped = false;
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            reached |= line.Contains("CGameStateRun::OnEnter", StringComparison.Ordinal) || line.Contains("CGameStatePause::OnEnter", StringComparison.Ordinal);
            closed |= (line.Contains("WM_CLOSE", StringComparison.Ordinal) || line.Contains("WM_DESTROY", StringComparison.Ordinal) || line.Contains(ExitEvent, StringComparison.Ordinal)) && !dropped;
            foreach (var d in Dropped) dropped |= line.Contains(d, StringComparison.Ordinal);
        }
        return reached && closed;
    }

    /// <summary>The run ended in <c>CGameStateNetworkStartup</c> (<see cref="InNetworkStartup(string)"/>) in the newest <c>*.netlog</c> written since <paramref name="since"/>; null: no such log, or it cannot be read.</summary>
    public static bool? InNetworkStartup(string folder, DateTimeOffset since) => Read(folder, since) is { } text ? InNetworkStartup(text) : null;

    /// <summary>
    /// A netlog's last state is <c>CGameStateNetworkStartup</c>: it logged <c>OnEnter()</c> and no <c>OnExit()</c> after it. The state looks for the router (UPnP, <c>UPNP_GetValidIGD</c>: up to ~30 s with the window not responding) and then
    /// waits for the punch-through server. The game logs the search's lines only when it is done, so a run closed during the search has none of them: the state is the evidence, not the UPnP lines.
    /// </summary>
    public static bool InNetworkStartup(string text)
    {
        var inside = false;
        foreach (var line in text.AsSpan().EnumerateLines())
            if (line.Contains("CGameStateNetworkStartup::OnEnter", StringComparison.Ordinal)) inside = true;
            else if (line.Contains("CGameStateNetworkStartup::OnExit", StringComparison.Ordinal)) inside = false;
        return inside;
    }

    /// <summary>The game's connect call (<see cref="Connect(string)"/>) in the newest <c>*.netlog</c> written since <paramref name="since"/> (the file's write time, UTC); null: no such log, or it cannot be read. An older log never counts.</summary>
    public static (bool Asked, int? Status)? Connect(string folder, DateTimeOffset since) => Read(folder, since) is { } text ? Connect(text) : null;

    /// <summary>
    /// The game's connect call in a netlog's text: <c>V1 -&gt; POST https://&lt;host&gt;/…/connect</c>, answered by <c>V1 &lt;- &lt;status&gt;: https://&lt;host&gt;/…/connect | body: …</c> (status 0: no reply). The game's threads
    /// interleave their lines, so a request line may be lost, cut short or logged after its answer: an answer counts by itself. Asked: a connect request or answer is there. Status: 200 when any connect answer is 200, else the
    /// last connect answer's; null when there is none.
    /// </summary>
    public static (bool Asked, int? Status) Connect(string text)
    {
        bool asked = false, ok = false;
        int? status = null;
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            if (line.IndexOf("V1 -> POST ", StringComparison.Ordinal) is var q and >= 0 && IsCall(line[(q + 11)..], "/connect"))
                asked = true;
            else if (line.IndexOf("V1 <- ", StringComparison.Ordinal) is var a and >= 0 && line[(a + 6)..] is var answer && answer.IndexOf(": ", StringComparison.Ordinal) is var colon and > 0
                && int.TryParse(answer[..colon], out var s) && IsCall(answer[(colon + 2)..], "/connect"))
            {
                (asked, status) = (true, s);
                ok |= s == 200;
            }
        }
        return (asked, ok ? 200 : status);
    }

    /// <summary>The address (up to <c> |</c> or the end of the line) is the game's call to <paramref name="path"/> (<c>/connect</c>, <c>/heartbeat</c>).</summary>
    static bool IsCall(ReadOnlySpan<char> rest, string path)
    {
        var end = rest.IndexOf(" |", StringComparison.Ordinal);
        return (end < 0 ? rest : rest[..end]).Trim().EndsWith(path, StringComparison.Ordinal);
    }

    /// <summary>The game's receive time-out: its <c>V1 WAITING</c> line for a request says <c>60000 ms elapsed</c> when the request has been waiting that long in all (not: with no byte for that long; a trickling reply that arrives late has the line too).</summary>
    const int ReceiveTimeoutMs = 60_000;

    /// <summary>The newest <c>*.netlog</c> written since <paramref name="since"/> has a <see cref="ReplyCut(string)"/>; false: no such log, or it cannot be read.</summary>
    public static bool ReplyCut(string folder, DateTimeOffset since) => Read(folder, since) is { } text && ReplyCut(text);

    /// <summary>
    /// The game's connect waited its whole 60 s receive time-out (<c>V1 WAITING: https://&lt;host&gt;/…/connect | 60000 ms elapsed...</c>) and nothing in the netlog shows that the reply was read: the game never left its first state
    /// (<c>CGameStateInit::OnExit()</c>), never parsed the reply (<c>read_from_json:</c>) and sent no other request (a hunt's heartbeat, a tutorial's <c>heartbeatScenario</c> or ping). The server answered 200 or not at all (#1118) and the reply did not get through,
    /// which is what a network that stops large transfers to the CDN does. A connect that took less than the time-out has no such line; one that answered 401 or 500 to 599 at any time is the server's own answer, never a cut.
    /// </summary>
    public static bool ReplyCut(string text)
    {
        bool waited = false;
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            if (line.IndexOf("V1 WAITING: ", StringComparison.Ordinal) is var w and >= 0 && line[(w + 12)..] is var wait && IsCall(wait, "/connect")
                && wait.IndexOf(" | ", StringComparison.Ordinal) is var bar and >= 0 && wait[(bar + 3)..] is var tail && tail.IndexOf(' ') is var space and > 0
                && int.TryParse(tail[..space], out var ms))
                waited |= ms >= ReceiveTimeoutMs;
            else if (line.Contains("CGameStateInit::OnExit", StringComparison.Ordinal) || line.Contains("read_from_json:", StringComparison.Ordinal))
                return false;
            else if (line.IndexOf("V1 -> POST ", StringComparison.Ordinal) is var q and >= 0 && !IsCall(line[(q + 11)..], "/connect") && line[(q + 11)..].Contains("://", StringComparison.Ordinal))
                return false;
            else if (line.IndexOf("V1 <- ", StringComparison.Ordinal) is var a and >= 0 && line[(a + 6)..] is var answer && answer.IndexOf(": ", StringComparison.Ordinal) is var colon and > 0
                && int.TryParse(answer[..colon], out var status) && IsCall(answer[(colon + 2)..], "/connect") && (status == 401 || status is >= 500 and <= 599))
                return false;
        }
        return waited;
    }

    /// <summary>Each game process writes this line first: a netlog that more than one start wrote has an earlier session's lines before the last one.</summary>
    const string SessionStart = "Log initialized";

    /// <summary>The game writes one <c>*.netlog</c> per start into the root of its exe's folder (#1725); <see cref="Tidy"/> moves them into this folder under it.</summary>
    public const string LogsFolder = "logs";

    /// <summary>How many netlogs <see cref="Tidy"/> keeps in <see cref="LogsFolder"/>.</summary>
    public const int Keep = 50;

    /// <summary>A netlog written within this time is left where it is: its game may still be writing it.</summary>
    public static readonly TimeSpan Settled = TimeSpan.FromMinutes(1);

    /// <summary>The <c>*.netlog</c> files of <paramref name="folder"/> (the exe's folder) and of its <see cref="LogsFolder"/>, newest write first; the current run's is still in the root.</summary>
    public static IEnumerable<FileInfo> NetLogs(string folder)
    {
        var logs = new DirectoryInfo(Path.Combine(folder, LogsFolder));
        return new DirectoryInfo(folder).EnumerateFiles("*.netlog").Concat(logs.Exists ? logs.EnumerateFiles("*.netlog") : []).OrderByDescending(f => f.LastWriteTimeUtc);
    }

    /// <summary>
    /// Moves the root's <c>*.netlog</c> files into <see cref="LogsFolder"/>, then deletes all but the newest <see cref="Keep"/> there (by write time). A file that is open (the game still runs, or another copy) or was written within
    /// <see cref="Settled"/> stays for the next pass. Nothing but <c>*.netlog</c> is touched; a failure is logged, never thrown: it runs on the exit path and at the launcher's start.
    /// </summary>
    public static void Tidy(string folder, ILogger? log = null)
    {
        try
        {
            var logs = Path.Combine(folder, LogsFolder);
            foreach (var f in new DirectoryInfo(folder).EnumerateFiles("*.netlog").ToList())
                try
                {
                    if (f.LastWriteTimeUtc > DateTime.UtcNow - Settled) continue;
                    using (new FileStream(f.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } // refused when anyone has it open
                    Directory.CreateDirectory(logs);
                    f.MoveTo(Path.Combine(logs, f.Name));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // open or in the way: the next pass
            if (!Directory.Exists(logs)) return;
            foreach (var failed in Cleanup.Delete(new DirectoryInfo(logs).EnumerateFiles("*.netlog").OrderByDescending(f => f.LastWriteTimeUtc).Skip(Keep).Select(f => f.FullName), false))
                log?.LogWarning("An old netlog could not be deleted: {Message}", failed);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { log?.LogWarning(e, "The game's netlogs could not be tidied"); }
    }

    /// <summary>The text of the newest <c>*.netlog</c> (<see cref="NetLogs"/>) of <paramref name="folder"/> when it was written since <paramref name="since"/>, from its last <see cref="SessionStart"/> line (the last session's); null otherwise or when it cannot be read.</summary>
    static string? Read(string folder, DateTimeOffset since)
    {
        try
        {
            var newest = NetLogs(folder).FirstOrDefault();
            if (newest is null || newest.LastWriteTimeUtc < since.UtcDateTime) return null;
            using var r = new StreamReader(new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var text = r.ReadToEnd();
            return text.LastIndexOf(SessionStart, StringComparison.Ordinal) is var start and > 0 ? text[start..] : text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; } // an empty, missing or invalid folder: unknown, never a throw into the exit path
    }
}
