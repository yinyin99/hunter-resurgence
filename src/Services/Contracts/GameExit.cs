namespace Resurgence.Services;

/// <summary>How the game the launcher watched ended (<see cref="ILauncherBridge.WhenGameExitsAsync"/>).</summary>
/// <param name="Seconds">How long it ran, from its start.</param>
/// <param name="Mode">"steam" or "nosteam": how that process was started.</param>
/// <param name="Early">true when the game ended within 20 s of its start</param>
/// <param name="Cause">when Early: steam (a start with Steam and the no-Steam retry after it both quit with 16010), blocked (Windows app control), runtime (a DLL missing), dll (a game file replaced: STATUS_ENTRYPOINT_NOT_FOUND), closed (exit 0), crash (anything else), or one of the game's own exit codes: session (16001), connect (16002), launch (16004), running (16007), settings (16008), graphics (16009, 16011); nowindow (a game started without Steam showed no window within a minute and the launcher ended it, whatever its exit code); when not Early only the game's own ones and nowindow, else null</param>
/// <param name="ClockAhead">Only for an early exit 0: how far this PC's clock is ahead of the server's (negative: behind) when it differs by more than a few minutes; null when it is in step or was not measured</param>
/// <param name="Display">Only for an early exit that is not a cause of its own (closed, crash or a graphics code) and not the clock's: the <c>display</c> install check's warning of the start it followed (its text, values and fix), which the dialog names instead of the generic text; null when it did not warn</param>
/// <param name="Direct">A direct start whose game did not connect (docs/launcher.md#direct-connection: a connect answer other than 200 in its netlog, or within 5 minutes its connect request without an answer or exit 16002), and what the player is told:
/// "kit" (the old connection setup is in place but the start again with it could not be made: the next start uses it), "setup" (the old setup is not in place and the server answers the launcher: it is offered), "offline" (the server
/// does not answer the launcher either); null for any other exit, and when the game was started again with the old setup (that game's exit is the one told). The dialog opens for it even after the early window.</param>
public sealed record GameExit(int ExitCode, int Seconds, string Mode, bool Early, string? Cause, TimeSpan? ClockAhead = null, InstallCheck? Display = null, string? Direct = null);
