using Resurgence.Launcher;
using static Resurgence.Tests.LauncherApp.LogLockTests;

namespace Resurgence.Tests.LauncherApp;

public class DoomedStrikeTests
{
    static byte[] H(string hex) => Convert.FromHexString(hex.Replace(" ", ""));

    // a synthetic exe: the seven places below (all above the other patches' places, below 8190); the call is at 6030, the dead test at 6200 and the sum at 6300; the real bytes are copied, the rest is zero
    static readonly DoomedStrike Strike = new("synthetic", Site: 6030, Dead: 6200, Damage: 6300, Checks: [
        (6000, DoomedStrike.Known.Checks[0].Expected),
        (6100, DoomedStrike.Known.Checks[1].Expected),
        (6200, DoomedStrike.Known.Checks[2].Expected),
        (6300, DoomedStrike.Known.Checks[3].Expected),
        (6400, DoomedStrike.Known.Checks[4].Expected),
        (6500, DoomedStrike.Known.Checks[5].Expected),
        (6600, DoomedStrike.Known.Checks[6].Expected),
    ]);

    static FakeGame Game(uint image = Image)
    {
        var game = LogLockTests.Game(image);
        foreach (var (at, expected) in Strike.Checks) H(expected).CopyTo(game.Memory, (int)at);
        return game;
    }

    public static IEnumerable<object[]> CheckNumbers => Enumerable.Range(1, 7).Select(n => new object[] { n });
    public static IEnumerable<object[]> EveryCheckFirstAndLastByte => CheckNumbers.SelectMany(n => new[] { false, true }.Select(last => new[] { n[0], last }));

    [Fact]
    public void TheRoutineIsTheExpectedBytesAtAnyBase()
    {
        // image 4194304 with the page above it, and image 134217728 with the page below it (the two calls are relative to the page)
        Assert.Equal("5250E8694B62FC5984C075368B89740400008D817412000083EC200F1104240F114C24105150E8E5BA76FC590F2F81A01200000F93C00F1004240F104C241083C4205AC3", Convert.ToHexString(DoomedStrike.Known.Code(4194304, 67108864)));
        Assert.Equal("5250E8694B22045984C075368B89740400008D817412000083EC200F1104240F114C24105150E8E5BA3604590F2F81A01200000F93C00F1004240F104C241083C4205AC3", Convert.ToHexString(DoomedStrike.Known.Code(134217728, 67108864)));
        Assert.Equal(DoomedStrike.Size, DoomedStrike.Known.Code(0, 0).Length);
        Assert.Equal(LogLock.Known.ExeSha256, DoomedStrike.Known.ExeSha256);
        Assert.Equal(7, DoomedStrike.Known.Checks.Length);
    }

    [Fact]
    public void TheRealChecksPutTheCallWhereTheOriginalTestIsAndTheJumpWhereTheEndOfTheChargeIs()
    {
        var known = DoomedStrike.Known;
        var (at, expected) = known.Checks[0];
        var bytes = H(expected);
        // mov eax, ebx at 3745613, then the call (at the site) whose own target is the dead test the routine calls
        Assert.Equal(known.Site, at + 30);
        Assert.Equal(H("8B C3 E8"), bytes[28..31]);
        Assert.Equal(known.Dead, unchecked(known.Site + 5 + BitConverter.ToUInt32(bytes, 31)));
        Assert.Equal(known.Dead, known.Checks[2].At);
        // test al, al; jnz (the routine's answer reaches this test) to where the second check reads: the same end of the charge as the other tests
        Assert.Equal(H("84 C0 0F 85"), bytes[35..39]);
        Assert.Equal(known.Checks[1].At, unchecked(at + 43 + BitConverter.ToUInt32(bytes, 39)));
        // the sum: its start and its return that removes its one argument
        Assert.Equal(known.Damage, known.Checks[3].At);
        Assert.Equal(H("C2 04 00"), H(known.Checks[4].Expected)[^3..]);
        // the game's own comparison reaches the same sum by the same call
        Assert.Equal(known.Damage, unchecked(known.Checks[5].At + 25 + BitConverter.ToUInt32(H(known.Checks[5].Expected), 21)));
    }

    [Fact]
    public void TheRoutineCallsTheDeadTestAndTheSumAndEndsWithThePopOfEdxAndTheReturn()
    {
        var known = DoomedStrike.Known;
        foreach (var image in new[] { Image, 134217728u })
        {
            var code = known.Code(image, Page);
            Assert.Equal(image + known.Dead, unchecked(Page + 7 + BitConverter.ToUInt32(code, 3)));
            Assert.Equal(image + known.Damage, unchecked(Page + 43 + BitConverter.ToUInt32(code, 39)));
            // jnz at 10 (7 = its displacement byte at 11) lands on the pop of edx at 66, the end of a dead animal's path and of the other
            Assert.Equal(66, 12 + code[11]);
            Assert.Equal(H("5A C3"), code[66..]);
        }
    }

    [Fact]
    public void TheRealPatchRunsThroughApplyOnAnImageBuiltFromItsOwnChecks()
    {
        var known = DoomedStrike.Known;
        var memory = new byte[4_000_000]; // past the last checked place
        foreach (var (at, expected) in known.Checks) H(expected).CopyTo(memory, (int)at);
        var game = new FakeGame(Image, memory);
        Assert.Null(known.Apply(game));
        Assert.Equal([Page, Image + known.Site + 1], game.Writes.Select(w => w.Address));
        Assert.Equal(known.Code(Image, Page), game.Writes[0].Bytes);
    }

    // a start applies the patch with no condition (the remote kill box unticked; the other patches are refused on this image and logged) and resumes the game
    [Fact]
    public void AStartAppliesTheStrikePatchWithNoCondition()
    {
        var known = DoomedStrike.Known;
        var memory = new byte[4_000_000];
        foreach (var (at, expected) in known.Checks) H(expected).CopyTo(memory, (int)at);
        var game = new FakeGame(Image, memory);
        var log = new GooseCallTests.Lines();
        Assert.Equal((true, (string?)null, (bool?)null), GameProcess.Patch(game, null, false, log));
        Assert.True(game.Resumed);
        Assert.Equal([Page, Image + known.Site + 1], game.Writes.Select(w => w.Address));
        Assert.Contains("The game's doomed strike patch is applied", log.Seen);
    }

    [Theory]
    [InlineData(Image)] // the page above the image
    [InlineData(134217728u)] // the page below the image
    public void OnTheExpectedBytesTheCallPointsAtTheRoutineAndOnlyItsTargetChanges(uint image)
    {
        var game = Game(image);
        var before = game.Memory.ToArray();
        Assert.Null(Strike.Apply(game));
        Assert.Equal([Page, image + 6031], game.Writes.Select(w => w.Address));
        Assert.Equal(Strike.Code(image, Page), game.Writes[0].Bytes);
        Assert.Equal(4, game.Writes[1].Bytes.Length);
        Assert.Equal(DoomedStrike.Size, game.Allocated);
        var call = game.Read(image + 6030, 5)!;
        Assert.Equal(232, call[0]);
        Assert.Equal(Page, unchecked(image + 6035 + BitConverter.ToUInt32(call, 1)));
        // nothing but the call's four bytes changed in the image
        var after = game.Memory;
        for (var i = 0; i < before.Length; i++) if (i is < 6031 or > 6034) Assert.Equal(before[i], after[i]);
    }

    [Theory]
    [MemberData(nameof(EveryCheckFirstAndLastByte))]
    public void AnyOtherValueInAnyOfTheCheckedPlacesWritesNothing(int n, bool last)
    {
        var game = Game();
        var (at, expected) = Strike.Checks[n - 1];
        game.Memory[at + (last ? H(expected).Length - 1 : 0)]++;
        Assert.Equal($"check {n} holds other values", Strike.Apply(game));
        Assert.Empty(game.Writes);
        Assert.Equal(0, game.Allocated);
    }

    [Theory]
    [MemberData(nameof(CheckNumbers))]
    public void AnUnreadablePlaceIsReportedAndWritesNothing(int n)
    {
        var checks = Strike.Checks.ToArray();
        checks[n - 1] = (8190, "00 00 00 00");
        var game = Game();
        Assert.Equal($"check {n} could not be read", (Strike with { Checks = checks }).Apply(game));
        Assert.Empty(game.Writes);
        Assert.Equal(0, game.Allocated);
        var unknownImage = new FakeGame(0, new byte[8192]);
        Assert.Equal("the game's memory could not be read", Strike.Apply(unknownImage));
        Assert.Empty(unknownImage.Writes);
    }

    [Fact]
    public void AnotherExeWritesNothing()
    {
        var other = new FakeGame(Image, new byte[8192]);
        Assert.Equal("check 1 holds other values", Strike.Apply(other));
        Assert.Empty(other.Writes);
        Assert.Equal(0, other.Allocated);
    }

    [Fact]
    public void ASecondApplicationChangesNothing()
    {
        var game = Game();
        Assert.Null(Strike.Apply(game));
        var memory = game.Memory.ToArray();
        // the call now points at the page, so the dead test's own bytes are still where the checks look but the first check no longer matches
        Assert.Equal("check 1 holds other values", Strike.Apply(game));
        Assert.Equal(2, game.Writes.Count);
        Assert.Equal(DoomedStrike.Size, game.Allocated);
        Assert.Equal(memory, game.Memory);
    }

    [Fact]
    public void NoMemoryAndAFailedWriteAreReportedAndTheCallKeepsItsBytes()
    {
        var noPage = Game();
        noPage.CanAllocate = false;
        var noRoutine = Game();
        noRoutine.WritesAllowed = 0;
        var noCall = Game();
        noCall.WritesAllowed = 1; // the routine is written, the call is not
        foreach (var (game, why) in new[] { (noPage, "no memory could be allocated in the game"), (noRoutine, "the routine could not be written"), (noCall, "the call could not be written") })
        {
            var call = game.Read(Image + 6030, 5);
            Assert.Equal(why, Strike.Apply(game));
            Assert.Equal(call, game.Read(Image + 6030, 5));
        }
        Assert.Empty(noPage.Writes);
        Assert.Empty(noRoutine.Writes);
        Assert.Equal([Page], noCall.Writes.Select(w => w.Address));
    }

    [Fact]
    public void TheOutcomeIsLoggedAndTheLogLockIsIndependent()
    {
        var game = Game();
        var log = new GooseCallTests.Lines();
        Strike.ApplyAndLog(game, log);
        Assert.Equal(["The game's doomed strike patch is applied"], log.Seen);

        var refused = Game();
        refused.Memory[6600]++;
        log = new GooseCallTests.Lines();
        Strike.ApplyAndLog(refused, log);
        Assert.True(Synthetic.ApplyAndResume(refused, log));
        Assert.Empty(refused.Writes.Where(w => w.Address == Image + 6031));
        Assert.Equal(["The game's doomed strike patch is not applied, the game starts without it: check 7 holds other values", "The game's log lock is applied"], log.Seen);
    }
}
