namespace Resurgence.Services;

/// <summary>One of the operator's links. <paramref name="Label"/> is a name, shown as it is; <paramref name="Claimed"/>: the player claimed its reward today (UTC).</summary>
public sealed record DailyLink(string Key, string Label, string Url, ReferralReward Reward, bool Claimed);

/// <summary>The links the operator has set (none: the Rewards page has no section) and <paramref name="ResetAt"/>, the next 00:00 UTC in unix seconds, when a claimed link can be claimed again (#1563).</summary>
public sealed record DailyLinks(DailyLink[] Links, long ResetAt);

/// <summary>The Rewards page's "Daily rewards": each link the operator sets gives a small reward once a day when it is opened from the page.</summary>
public interface IDailyLinksService
{
    /// <summary>The signed-in player's links; null signed out or when the server does not answer. Never throws.</summary>
    Task<DailyLinks?> GetAsync();

    /// <summary>Claims the reward of the link <paramref name="key"/> (paid once per link and day). A claim that fails is not an error: the page opens the link all the same. Never throws.</summary>
    Task ClaimAsync(string key);
}
