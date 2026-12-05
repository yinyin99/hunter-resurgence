namespace Resurgence.Services.Mocks;

public sealed class MockAccountService : IAccountService
{
    string avatar = "avatar-05";
    public event Action? Changed;

    public Task<Account> AccountAsync() => Task.FromResult(new Account(avatar));

    // 54 pictures and one locked one
    public Task<IReadOnlyList<AvatarChoice>> AvatarsAsync() =>
        Task.FromResult<IReadOnlyList<AvatarChoice>>([.. Enumerable.Range(1, 54).Select(i => new AvatarChoice($"avatar-{i:00}", $"Avatar {i}", false)), new("avatar-locked", "Locked Avatar", true, 224)]);

    // what an account that played a while has unlocked; the choice is the visitor's own, as the avatar is
    string? header;
    static readonly HeaderPicture[] headers =
    [
        .. Enumerable.Range(1, 3).Select(i => new HeaderPicture($"species_{i}.png", "Animals")),
        .. Enumerable.Range(1, 2).Select(i => new HeaderPicture($"weapons_{i}.png", "Weapons")),
        .. Enumerable.Range(1, 4).Select(i => new HeaderPicture($"exploration_{i}.png", "Exploration")),
    ];

    public Task<HeaderChoices> HeaderPicturesAsync() => Task.FromResult(new HeaderChoices(header, headers));

    public Task<Result> SetHeaderPictureAsync(string file)
    {
        if (file.Length > 0 && !headers.Any(h => h.File == file)) return Task.FromResult(Result.Fail("Store.Oops"));
        header = file.Length > 0 ? file : null;
        return Task.FromResult(Result.Success);
    }

    public Task<Result> SetAvatarAsync(string id) { avatar = id; Changed?.Invoke(); return Task.FromResult(Result.Success); }

    // the mock session (MockSessionService) is metric: only the call and the change event are the real ones
    public Task<Result> SetImperialAsync(bool imperial) { Changed?.Invoke(); return Task.FromResult(Result.Success); }
    public Task<Result> SetTimeZoneAsync(string zone) { Changed?.Invoke(); return Task.FromResult(Result.Success); }

    // two bans to lift; the list is the visitor's own, as the avatar is
    readonly List<GameBan> bans = [new("Hunter04", new(2026, 11, 20, 9, 30, 0, DateTimeKind.Utc), "avatar-12"), new("Hunter02", new(2026, 11, 3, 14, 5, 0, DateTimeKind.Utc), "avatar-31")];

    public Task<IReadOnlyList<GameBan>> GameBansAsync() => Task.FromResult<IReadOnlyList<GameBan>>([.. bans]);

    public Task<Result> UnbanAsync(string handle) => Task.FromResult(bans.RemoveAll(b => b.Handle == handle) > 0 ? Result.Success : Result.Fail("Store.Oops"));

    static RewardItem I(string text, int id) => new(text, id);
    static RewardItem Em(int n) => new($"{n} Em$", null);

    // no recruits yet
    public Task<Recruiting> RecruitingAsync() => Task.FromResult(new Recruiting("https://example.com/signup?ref=Hunter01",
    [
        new("500 Em$", [Em(50)], [I("Scent Spray - 10 Uses", 161)]),
        new("1000 Em$", [Em(100), I("Camp Supplies - 10 Pack", 75)], [I("Scent Spray - 10 Uses", 161)]),
        new("2000 Em$", [Em(200), I("Camp Supplies - 15 Pack", 76)], [I("Scent Spray - 10 Uses", 161), I("Carved Call", 77)]),
        new("3000 Em$", [Em(300), I("Camp Supplies - 50 Pack", 78)], [I("Scent Spray - 10 Uses", 161), I("Deer Caller", 79), I("Tree Stand - Forest Camo", 80)]),
        new("5000 Em$", [Em(500), I("Camp Supplies - 50 Pack x 2", 78)], [I("Scent Spray - 10 Uses", 161), I("Deer Rattle", 81), I("Tree Stand - Forest Camo", 80), I("Rifle - Engraved", 82), I("Hunting Tower - Woodland", 83)]),
    ], []));
}
