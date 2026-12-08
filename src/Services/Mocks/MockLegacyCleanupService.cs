namespace Resurgence.Services.Mocks;

/// <param name="mock">"legacy" (every part found; Remove removes them all) or "legacy:refused" (Remove keeps the certificate authority, as when the player says No at Windows' prompt); else nothing is found.</param>
public sealed class MockLegacyCleanupService(string? mock = null) : ILegacyCleanupService
{
    public IReadOnlyList<string> Found { get; private set; } = mock is "legacy" or "legacy:refused" ? ["hosts", "ca", "leaf"] : [];

    public string Folder => @"C:\Users\Hunter\AppData\Local\hunter-resurgence-play";

    public void BringLauncherToFront() { }

    public Task<LegacyRemoval> RemoveAsync()
    {
        string[] refused = mock == "legacy:refused" ? ["ca"] : [];
        var r = new LegacyRemoval([.. Found.Except(refused)], [.. Found.Intersect(refused)]);
        Found = r.Refused;
        return Task.FromResult(r);
    }
}
