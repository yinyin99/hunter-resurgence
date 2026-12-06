namespace Resurgence.Services.Mocks;

/// <summary>Invented addresses and a link, and 12 hours played on this server; nothing while signed out. Mock "donate:short" is 11 h 59 min played here (the entry greyed out), "donate:off" has the threshold 0 and "donate:bare" has no way set.</summary>
public sealed class MockDonateService(ISessionService sessions, string? mock = null) : IDonateService
{
    static readonly DonateWay[] Ways =
    [
        new("btc", "bc1qmockaddressmockaddressmockaddressmo"), new("eth", "MockEthereumAddressMockEthereumAddress00"),
        new("sol", "MockSolanaAddressMockSolanaAddress123456"), new("ltc", "ltc1qmockaddressmockaddressmockaddressmo"),
        new("kofi", "https://ko-fi.com/example"),
    ];

    public async Task<Donation?> GetAsync() => await sessions.CurrentAsync() is null ? null
        : new(mock == "donate:off" ? 0 : 12, mock == "donate:short" ? 11 * 3600 + 59 * 60 : 12 * 3600, mock == "donate:bare" ? [] : Ways);
}
