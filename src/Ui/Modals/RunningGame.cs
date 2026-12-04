using Resurgence.Services;

namespace Resurgence.Ui.Modals;

/// <summary>
/// Whether a game the launcher started still runs (#1171: the page stops its endless animations meanwhile, see the launcher's <c>Routes</c>). One per launcher, outside the page's scope, so a page
/// loaded again during a hunt (a language switch, a recovered renderer, GPU or browser process) still knows; the website, which starts no game, gets one per <see cref="ModalService"/>.
/// </summary>
public sealed class RunningGame
{
    readonly object gate = new();
    int latest;

    public bool Running { get; private set; }

    /// <summary>The exit dialog a game's end opened and nobody has answered (<see cref="ModalService.GameEnded"/>). A page built again (#1325: the launcher replaces its page control when it lost its drawing; also a language switch or a recovered renderer) has a new <see cref="ModalService"/> and shows it again (<see cref="ModalService.Reshow"/>). A new start, or any other dialog or closing it, clears it.</summary>
    public PendingExit? PendingExit { get; set; }

    /// <summary>The start panel (<see cref="SteamStart"/>: the router hint, the Steam note) was clicked away, timed out, or the game ended. Kept here, not on the page's <see cref="ModalService"/>: a page built again (#1325) must not show the panel of a start that is over, over the exit dialog.</summary>
    public bool SteamNoteGone { get; set; }

    /// <summary>Raised when <see cref="Running"/> changes (any thread).</summary>
    public event Action? Changed;

    /// <summary>A game was started: it runs until <see cref="Ended"/> is called with the number returned here.</summary>
    public int Started()
    {
        int start;
        lock (gate) { start = ++latest; Running = true; PendingExit = null; }
        Changed?.Invoke();
        return start;
    }

    /// <summary>The watch of start <paramref name="start"/> has ended: no game runs any more, unless a newer start was made since.</summary>
    public void Ended(int start)
    {
        lock (gate)
        {
            if (start != latest) return;
            Running = false;
        }
        Changed?.Invoke();
    }
}

/// <summary>The exit dialog of the game's last end (<see cref="RunningGame.PendingExit"/>). <see cref="ReportSent"/>: the dialog already sent the problem report by itself (the player agreed to that), so a page that shows it again does not send it a second time.</summary>
public sealed record PendingExit(GameExit Exit, bool Tutorial)
{
    public bool ReportSent { get; set; }
}
