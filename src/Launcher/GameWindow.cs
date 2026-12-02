using System.Windows;

namespace Resurgence.Launcher;

/// <summary>#1271: what the launcher window does around the game, as decisions of its own (<see cref="MainWindow"/> applies them, on the UI thread). It remembers the last state that was not minimized, so the question of the close
/// button and the game's closing both bring the window back to it.</summary>
public sealed class GameWindow(bool maximized = false)
{
    /// <summary>The last state that was not minimized was Maximized.</summary>
    public bool Maximized { get; private set; } = maximized;

    /// <summary>The close question is open (it keeps the window minimized when it is answered No, and holds the restore of a game that closes meanwhile).</summary>
    public bool Asking { get; set; }

    bool restorePending;

    /// <summary>The window's state changed.</summary>
    public void Changed(WindowState now) { if (now != WindowState.Minimized) Maximized = now == WindowState.Maximized; }

    /// <summary>A minimized window goes back to the state it had before; one that is shown (restored by hand) stays as it is.</summary>
    public static WindowState Back(WindowState now, bool wasMaximized) => now != WindowState.Minimized ? now : wasMaximized ? WindowState.Maximized : WindowState.Normal;

    /// <summary>The game has closed: the state to take and to bring to the front, or null while the close question is open (the answer decides, <see cref="Answered"/>).</summary>
    public WindowState? Restore(WindowState now)
    {
        if (!Asking) return Back(now, Maximized);
        restorePending = true;
        return null;
    }

    /// <summary>The state the close question is shown in: a dialog centres on a visible owner, and the remembered state is kept (Normal would forget a maximized window).</summary>
    public WindowState ForQuestion(WindowState now) => Back(now, Maximized);

    /// <summary>The question was answered No: minimized again, unless the game closed while it was open (its exit dialog is waiting in this window); null: stays as it is. Ends the question.</summary>
    public WindowState? Answered()
    {
        Asking = false;
        var closed = restorePending;
        restorePending = false;
        return closed ? null : WindowState.Minimized;
    }
}
