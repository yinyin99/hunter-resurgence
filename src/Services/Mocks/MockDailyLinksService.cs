namespace Resurgence.Services.Mocks;

/// <summary>
/// Three invented links kept per circuit (the website) or per run (the launcher), the first one already claimed; a claim marks the link claimed and, with the mock wallet, adds its gm$ and a "Daily reward" row to it.
/// Development states: <c>dailylinks:none</c> (none is set: no section), <c>dailylinks:claimed</c> (all three are claimed).
/// </summary>
public sealed class MockDailyLinksService(string? mock = null, MockWalletState? wallet = null) : IDailyLinksService
{
    static readonly ReferralReward Fifty = new(50, 0, null);

    // the second reward has an item (MockStoreService's items, so the picture is the store's) beside the gm$
    readonly List<DailyLink> links = mock == "dailylinks:none" ? [] :
    [
        new("profile", "Example profile", "https://example.com/profile", Fifty, true),
        new("code", "Example code page", "https://example.com/code", new(50, 0, [new(1225, "Rifle Ammo A", 2)]), mock == "dailylinks:claimed"),
        new("site", "Example website", "https://example.com/", Fifty, mock == "dailylinks:claimed"),
    ];

    public Task<DailyLinks?> GetAsync()
    {
        var tomorrow = DateTimeOffset.UtcNow.Date.AddDays(1);
        return Task.FromResult<DailyLinks?>(new([.. links], new DateTimeOffset(tomorrow, TimeSpan.Zero).ToUnixTimeSeconds()));
    }

    public Task ClaimAsync(string key)
    {
        var at = links.FindIndex(l => l.Key == key && !l.Claimed);
        if (at < 0) return Task.CompletedTask;
        wallet?.Earn(links[at].Reward.Gm, "Daily reward");
        links[at] = links[at] with { Claimed = true };
        return Task.CompletedTask;
    }
}
