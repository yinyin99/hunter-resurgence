namespace Resurgence.Services.Mocks;

/// <summary>The project's first posts, in English, newest first: the mock website and the launcher without a server show them.</summary>
public sealed class MockNewsFeedService : INewsFeedService
{
    static readonly IReadOnlyList<NewsPost> Posts =
    [
        new(3, new(2026, 11, 17, 20, 0, 0, TimeSpan.Zero), false, "Launcher 0.31: Game check and \"Report a problem\" feature added",
            "The launcher now checks your game before every hunt: version, files, folder, Steam and setup. If something is wrong, it tells you how to fix it. If the game is not found, choose its folder in Settings, Game Folder. If the game won't start, Settings, Report a problem sends us your logs.",
            "link:source", "Follow the project on GitHub", "slot:competition-hero-170039"),
        new(1, new(2026, 11, 9, 11, 0, 0, TimeSpan.Zero), false, "Hunter Resurgence is in development",
            "The community server is being built in the open. Accounts, restoring your backup and this website are taking shape, and the server opens to the public soon.",
            "link:source", "Follow the project on GitHub", "slot:competition-hero-170026"),
    ];

    public Task<IReadOnlyList<NewsPost>> PostsAsync(string language) => Task.FromResult(Posts);
}
