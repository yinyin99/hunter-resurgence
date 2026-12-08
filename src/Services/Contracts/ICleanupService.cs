namespace Resurgence.Services;

/// <summary>What an older setup left on this PC. <paramref name="Programs"/>: full paths of old programs that still run; <paramref name="Folders"/>: old unpacked folders;
/// <paramref name="Logs"/>: stray game logs in the game's install folder. (The old connection setup has its own removal: <see cref="ILegacyCleanupService"/>.)</summary>
public sealed record OldSetup(IReadOnlyList<string> Programs, IReadOnlyList<string> Folders, IReadOnlyList<string> Logs)
{
    public bool Any => Programs.Count + Folders.Count + Logs.Count > 0;
}

/// <summary>The clean-up of an older setup on the first start after the install (docs/launcher.md#install-and-uninstall). Only what <see cref="OldSetup"/> lists is ever touched.</summary>
public interface ICleanupService
{
    /// <summary>What was found, on the first start after the install only (and once); null at every other start and when there is nothing.</summary>
    Task<OldSetup?> FindAsync();

    /// <summary>Stops the listed programs, then deletes the listed folders and logs. A failure's <see cref="Result.Error"/> is a message of the system.</summary>
    Task<Result> CleanAsync(OldSetup found);
}
