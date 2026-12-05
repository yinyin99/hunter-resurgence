namespace Resurgence.Services;

/// <summary>A downtime the operator announced (docs/server.md#planned-downtime): when it starts, how long it is expected to take and the operator's note, the last two when given.</summary>
public sealed record PlannedMaintenance(DateTimeOffset At, int? Minutes, string? Note)
{
    /// <summary>A hunt started this close to <see cref="At"/> is cut by it soon: the start asks first.</summary>
    public static readonly TimeSpan Soon = TimeSpan.FromMinutes(5);

    /// <summary>Not over yet at <paramref name="now"/>: the banner shows until the time comes.</summary>
    public bool Pending(DateTimeOffset now) => At > now;

    /// <summary>Within <see cref="Soon"/> of the start, and not over.</summary>
    public bool IsSoon(DateTimeOffset now) => Pending(now) && At - now <= Soon;
}

/// <summary>The banner of the website and the launcher, and the warning before a hunt starts in the last minutes before a downtime.</summary>
public interface IMaintenanceService
{
    /// <summary>The announced downtime that has not started, or null when none is announced or the server cannot be reached or does not answer. Never throws.</summary>
    Task<PlannedMaintenance?> GetAsync();
}
