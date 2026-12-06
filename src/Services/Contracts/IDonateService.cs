namespace Resurgence.Services;

/// <summary>One way to donate the operator has set: <paramref name="Id"/> is <c>btc</c>, <c>eth</c>, <c>sol</c> or <c>ltc</c> with the coin's address in <paramref name="Address"/>, or <c>kofi</c> with the link.</summary>
public sealed record DonateWay(string Id, string Address)
{
    /// <summary>The one rule for the Ko-fi link, as the server's setting check: an absolute <c>https</c> address (the scheme in any case); anything else is no link.</summary>
    public static bool IsSecureLink(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    /// <summary>The way can be shown: a coin's address, or a Ko-fi link that opens.</summary>
    public bool Shows => Id != "kofi" || IsSecureLink(Address);
}

/// <summary>What the Donate page needs: the threshold (the server's <c>donate_min_hours</c>, 0 is off for everyone), the seconds the player has played on this server (the statistics' <c>huntSecondsHere</c>, not the restored time) and the ways that are set.</summary>
public sealed record Donation(int MinHours, long Seconds, IReadOnlyList<DonateWay> Ways)
{
    /// <summary>The page and its menu entry show: the threshold is on, the player has played that long and there is a way to donate that can be shown.</summary>
    public bool Open => MinHours > 0 && Seconds >= MinHours * 3600L && Ways.Any(w => w.Shows);
}

/// <summary>The Donate page's settings for the signed-in player (docs/website.md#donate).</summary>
public interface IDonateService
{
    /// <summary>Null when signed out or without an answer: no page, no menu entry.</summary>
    Task<Donation?> GetAsync();
}
