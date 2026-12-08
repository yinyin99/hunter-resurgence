namespace Resurgence.Services;

/// <summary>What the removal of the old connection setup did: the parts removed and the parts that stayed (the player said No at Windows' prompt for it, or it could not be removed).</summary>
public sealed record LegacyRemoval(IReadOnlyList<string> Removed, IReadOnlyList<string> Refused);

/// <summary>
/// The old connection setup (the player kit the launcher had before the direct connection) still on this PC, and its removal (docs/launcher.md#removing-the-old-connection-setup).
/// The website and the mock find none.
/// </summary>
public interface ILegacyCleanupService
{
    /// <summary>The parts on this PC: "hosts" (the block of the hosts file), "ca" (the certificate authority in the player's trust list), "leaf" (its certificate's key and folder). Empty: nothing left; Settings then has no item.</summary>
    IReadOnlyList<string> Found { get; }

    /// <summary>The folder of the old setup's certificate, which the dialog names.</summary>
    string Folder { get; }

    /// <summary>Removes every part found (Windows asks for administrator rights for the hosts file and to confirm deleting the certificate); the start is recorded first, so it never runs by itself again, then the outcome. It runs by itself once, after a direct session that connected (<see cref="GameExit.LegacyCleanup"/>); Settings runs it too.</summary>
    Task<LegacyRemoval> RemoveAsync();

    /// <summary>Brings the launcher's window to the front, restored when minimized: the popup that explains the removal (<c>LegacyNoticeModal</c>) opens in a window the player looks at, before Windows asks anything. The website and the mock do nothing.</summary>
    void BringLauncherToFront();
}
