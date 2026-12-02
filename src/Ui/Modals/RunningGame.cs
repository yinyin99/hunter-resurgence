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

    /// <summary>Raised when <see cref="Running"/> changes (any thread).</summary>
    public event Action? Changed;

    /// <summary>A game was started: it runs until <see cref="Ended"/> is called with the number returned here.</summary>
    public int Started()
    {
        int start;
        lock (gate) { start = ++latest; Running = true; }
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
