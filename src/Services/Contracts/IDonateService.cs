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
    /// <summary>The page is on: the threshold is above 0 and there is a way to donate that can be shown. A player below the threshold still sees the menu entry, greyed out.</summary>
    public bool Offered => MinHours > 0 && Ways.Any(w => w.Shows);

    /// <summary>The page opens and its menu entry is a link: it is on and the player has played the threshold.</summary>
    public bool Open => Offered && Seconds >= MinHours * 3600L;

    /// <summary>The whole hours still to play on this server, rounded up and at least 1 (what the greyed entry says).</summary>
    public int HoursLeft => (int)Math.Max(1, (MinHours * 3600L - Seconds + 3599) / 3600);
}

/// <summary>The Donate page's settings for the signed-in player (docs/website.md#donate).</summary>
public interface IDonateService
{
    /// <summary>Null when signed out or without an answer: no page, no menu entry.</summary>
    Task<Donation?> GetAsync();
}
