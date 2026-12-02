using System.Windows;
using Resurgence.Ui.Modals;

namespace Resurgence.Launcher;

/// <summary>
/// #1271: the launcher window follows <see cref="RunningGame"/>, the one state that already covers overlapping starts (true from a start until the LATEST start's watch has ended, also when the game never appeared or its watch failed).
/// On the edge to running the window is minimized (with the Game settings' box on); on the edge back it returns to the state it had before and comes to the front, before the exit dialogs, so they show. <see cref="Sync"/> runs on the UI thread
/// (<see cref="MainWindow"/> calls it from <see cref="RunningGame.Changed"/> and waits for it, so the restore is done before the exit dialog opens); it reads the state, so a burst of changes is one edge or none.
/// </summary>
/// <param name="enabled">The box "Minimize the launcher while the game runs", read at the edge to running.</param>
/// <param name="get">The window's state now.</param>
/// <param name="set">Sets the window's state.</param>
/// <param name="activate">Brings the window to the front.</param>
/// <param name="maximized">The window's state at its creation.</param>
public sealed class GameWindow(RunningGame game, Func<bool> enabled, Func<WindowState> get, Action<WindowState> set, Action activate, bool maximized = false)
{
    /// <summary>The last state that was not minimized was Maximized: what the window goes back to (and what the next start saves).</summary>
    public bool Maximized { get; private set; } = maximized;

    /// <summary>The close question is open: it keeps the window minimized when answered No, and holds the move to minimized of a start, and the restore of a game that closes meanwhile, until its answer.</summary>
    public bool Asking { get; set; }

    bool running, minimizedByUs, restorePending;

    /// <summary>The window's state changed (<c>StateChanged</c>).</summary>
    public void Changed() { if (get() is var now && now != WindowState.Minimized) Maximized = now == WindowState.Maximized; }

    /// <summary>A minimized window goes back to the state it had before; one that is shown (restored by hand) stays as it is.</summary>
    public static WindowState Back(WindowState now, bool wasMaximized) => now != WindowState.Minimized ? now : wasMaximized ? WindowState.Maximized : WindowState.Normal;

    public void Sync()
    {
        if (game.Running == running) return;
        running = game.Running;
        if (running)
        {
            // a start: once. A player who restores the window by hand keeps it until the game closes. The close question can be open already (it opens for the running process, a moment before the start is reported):
            // the move waits for its answer (No minimizes), but the exit stays ours
            if (!(minimizedByUs = enabled())) return;
            Changed(); // the state to go back to
            if (!Asking) set(WindowState.Minimized);
        }
        else if (minimizedByUs) Restore();
    }

    void Restore()
    {
        // the close question is open: its answer decides (Answered)
        if (Asking) { restorePending = true; return; }
        minimizedByUs = false;
        set(Back(get(), Maximized));
        activate();
    }

    /// <summary>The state the close question is shown in: a dialog centres on a visible owner, and the remembered state is kept (Normal would forget a maximized window).</summary>
    public WindowState ForQuestion() => Back(get(), Maximized);

    /// <summary>The question was answered No: minimized again, unless the game closed while it was open (its exit dialog is waiting in this window); null: stays as it is. Ends the question.</summary>
    public WindowState? Answered()
    {
        Asking = false;
        var closed = restorePending;
        restorePending = false;
        if (closed) minimizedByUs = false;
        return closed ? null : WindowState.Minimized;
    }
}
