using Resurgence.Launcher;
using static Resurgence.Tests.LauncherApp.LogLockTests;

namespace Resurgence.Tests.LauncherApp;

public class SpawnFuelTests
{
    static byte[] H(string hex) => Convert.FromHexString(hex.Replace(" ", ""));

    // an image built from the real checks (the exe's size is past the last one)
    static FakeGame Game(uint image = Image)
    {
        var memory = new byte[10_700_000];
        foreach (var (at, expected) in SpawnFuel.Known.Checks) RabbitSound.Expect(expected, image).CopyTo(memory, (int)at);
        return new(image, memory);
    }

    public static IEnumerable<object[]> CheckNumbers => Enumerable.Range(1, SpawnFuel.Known.Checks.Length).Select(n => new object[] { n });
    public static IEnumerable<object[]> EveryCheckFirstAndLastByte => CheckNumbers.SelectMany(n => new[] { false, true }.Select(last => new[] { n[0], last }));

    [Fact]
    public void TheNewBytesCallTheFunctionTheLodgeRefillCallsAndStoreItsResultInTheSameField()
    {
        var known = SpawnFuel.Known;
        var was = H(SpawnFuel.Was);
        var now = H(SpawnFuel.Now);
        Assert.Equal(12, was.Length);
        Assert.Equal(was.Length, now.Length);
        // the fourth check starts with the replaced bytes, at the site
        Assert.Equal(known.Site, known.Checks[3].At);
        Assert.Equal(was, H(known.Checks[3].Expected)[..was.Length]);
        Assert.Equal(LogLock.Known.ExeSha256, known.ExeSha256);
        var total = known.Checks[5].At;
        // the call (after one byte that moves the item into the register the function takes) is relative: from the end of the call it lands on the checked total-fuel function
        Assert.Equal(H("91 E8"), now[..2]);
        Assert.Equal(total, known.Site + 6 + BitConverter.ToUInt32(now, 2));
        // the lodge refill calls the same function, and the item it passes comes from the same search the car's start does
        var refill = H(known.Checks[9].Expected);
        Assert.Equal(H("E8"), refill[15..16]);
        Assert.Equal(total, known.Checks[9].At + 20 + BitConverter.ToUInt32(refill, 16));
        // the old and the new code store into the car's field the refill stores into, tests, and the pick-up reads back
        var field = H("50 12 00 00");
        Assert.Equal(field, was[8..]);
        Assert.Equal(field, now[8..]);
        Assert.Equal(field, refill[22..26]);
        Assert.Equal(field, H(known.Checks[10].Expected)[2..6]);
        Assert.Equal(field, H(known.Checks[12].Expected)[2..6]);
        // the same store of a byte from a register (the new one from the register the function returns in)
        Assert.Equal(was[6], now[6]);
        Assert.Equal(refill[20], now[6]);
        // the item's fuel byte the old code read is the one the pick-up writes back
        Assert.Equal(was[2..6], H(known.Checks[12].Expected)[8..12]);
        // the clamp constant (the largest gauge value) the function compares with
        Assert.Equal(100, H(known.Checks[6].Expected)[0]);
        Assert.Equal(100, H(known.Checks[10].Expected)[6]);
    }

    [Theory]
    [InlineData(Image)]
    [InlineData(134217728u)] // the checks' addresses follow the image
    public void OnTheExpectedBytesTheTwelveSiteBytesChangeInOneWriteAndNothingIsAllocated(uint image)
    {
        var known = SpawnFuel.Known;
        var game = Game(image);
        var before = game.Memory.ToArray();
        Assert.Null(known.Apply(game));
        var write = Assert.Single(game.Writes);
        Assert.Equal(image + known.Site, write.Address);
        Assert.Equal(H(SpawnFuel.Now), write.Bytes);
        Assert.Equal(0, game.Allocated);
        for (var i = 0; i < before.Length; i++)
            if (i < known.Site || i >= known.Site + 12) Assert.Equal(before[i], game.Memory[i]);
        Assert.Equal(H(SpawnFuel.Now), game.Memory[(int)known.Site..((int)known.Site + 12)]);
    }

    [Theory]
    [MemberData(nameof(EveryCheckFirstAndLastByte))]
    public void AnyOtherValueInAnyOfTheCheckedPlacesWritesNothing(int n, bool last)
    {
        var game = Game();
        var (at, expected) = SpawnFuel.Known.Checks[n - 1];
        game.Memory[at + (last ? RabbitSound.Expect(expected, Image).Length - 1 : 0)]++;
        Assert.Equal($"check {n} holds other values", SpawnFuel.Known.Apply(game));
        Assert.Empty(game.Writes);
    }

    [Theory]
    [MemberData(nameof(CheckNumbers))]
    public void AnUnreadablePlaceIsReportedAndWritesNothing(int n)
    {
        var checks = SpawnFuel.Known.Checks.ToArray();
        checks[n - 1] = (10_699_999, "00 00 00 00");
        var game = Game();
        Assert.Equal($"check {n} could not be read", (SpawnFuel.Known with { Checks = checks }).Apply(game));
        Assert.Empty(game.Writes);
        var unknownImage = new FakeGame(0, new byte[8192]);
        Assert.Equal("the game's memory could not be read", SpawnFuel.Known.Apply(unknownImage));
        Assert.Empty(unknownImage.Writes);
    }

    [Fact]
    public void ASecondApplicationChangesNothingAndAFailedWriteLeavesTheSiteAsItWas()
    {
        var game = Game();
        Assert.Null(SpawnFuel.Known.Apply(game));
        var memory = game.Memory.ToArray();
        Assert.Equal("check 4 holds other values", SpawnFuel.Known.Apply(game));
        Assert.Single(game.Writes);
        Assert.Equal(memory, game.Memory);

        var refused = Game();
        refused.WritesAllowed = 0;
        Assert.Equal("the bytes could not be written", SpawnFuel.Known.Apply(refused));
        Assert.Equal(H(SpawnFuel.Was), refused.Memory[(int)SpawnFuel.Known.Site..((int)SpawnFuel.Known.Site + 12)]);
    }

    // none of the other patches checks or writes any of the 12 bytes (the checks of every other patch record, from the launcher's assembly)
    [Fact]
    public void ItNeverOverlapsAnotherPatch()
    {
        var site = (From: SpawnFuel.Known.Site, To: SpawnFuel.Known.Site + 12);
        var others = typeof(SpawnFuel).Assembly.GetTypes().Where(t => t != typeof(SpawnFuel))
            .Select(t => (t.Name, Known: t.GetField("Known")?.GetValue(null)))
            .Select(x => (x.Name, Checks: x.Known?.GetType().GetProperty("Checks")?.GetValue(x.Known) as (uint At, string Expected)[]))
            .Where(x => x.Checks is not null)
            .ToArray();
        // the patches that read or write places of the game by their checks (the ones that have none touch other places by their own offsets)
        Assert.True(others.Length >= 15);
        foreach (var (name, checks) in others)
            foreach (var (at, expected) in checks!)
            {
                var to = at + (uint)RabbitSound.Expect(expected, 0).Length;
                Assert.True(to <= site.From || site.To <= at, $"{name} has a check at {at} that overlaps the spawn fuel patch");
            }
    }

    // a start applies the patch with no condition (a kit start; the other patches are refused on this image and logged) and resumes the game
    [Fact]
    public void AStartAppliesTheSpawnFuelPatchWithNoCondition()
    {
        var game = Game();
        var log = new GooseCallTests.Lines();
        Assert.Equal((true, (string?)null, (bool?)null), GameProcess.Patch(game, null, log));
        Assert.True(game.Resumed);
        Assert.Contains(game.Writes, w => w.Address == Image + SpawnFuel.Known.Site && w.Bytes.SequenceEqual(H(SpawnFuel.Now)));
        Assert.Contains("The game's spawn fuel patch is applied", log.Seen);
    }

    [Fact]
    public void TheOutcomeIsLoggedAndTheLogLockIsIndependent()
    {
        var refused = Game();
        refused.Memory[SpawnFuel.Known.Checks[3].At]++;
        var log = new GooseCallTests.Lines();
        SpawnFuel.Known.ApplyAndLog(refused, log);
        Assert.True(Synthetic.ApplyAndResume(refused, log));
        Assert.Empty(refused.Writes.Where(w => w.Address == Image + SpawnFuel.Known.Site));
        Assert.Equal("The game's spawn fuel patch is not applied, the game starts without it: check 4 holds other values", log.Seen[0]);
        Assert.True(refused.Resumed);
    }
}
