using Resurgence.Launcher;
using static Resurgence.Tests.LauncherApp.LogLockTests;

namespace Resurgence.Tests.LauncherApp;

public class DoomedStrikeTests
{
    static byte[] H(string hex) => Convert.FromHexString(hex.Replace(" ", ""));

    // a synthetic exe: the five places below (all above the other patches' places, below 8190); the site is 26 bytes into the first place, as in the real exe; the real bytes are copied, the rest is zero
    static readonly DoomedStrike Strike = new("synthetic", Site: 6030, Back: 6038, Skip: 6100, Damage: 6200, Checks: [
        (6004, DoomedStrike.Known.Checks[0].Expected),
        (6100, DoomedStrike.Known.Checks[1].Expected),
        (6200, DoomedStrike.Known.Checks[2].Expected),
        (6300, DoomedStrike.Known.Checks[3].Expected),
        (6400, DoomedStrike.Known.Checks[4].Expected),
    ]);

    static FakeGame Game(uint image = Image)
    {
        var game = LogLockTests.Game(image);
        foreach (var (at, expected) in Strike.Checks) H(expected).CopyTo(game.Memory, (int)at);
        return game;
    }

    public static IEnumerable<object[]> CheckNumbers => Enumerable.Range(1, 5).Select(n => new object[] { n });
    public static IEnumerable<object[]> EveryCheckFirstAndLastByte => CheckNumbers.SelectMany(n => new[] { false, true }.Select(last => new[] { n[0], last }));

    [Fact]
    public void TheRoutineIsTheExpectedBytesAtAnyBase()
    {
        // image 4194304 with the page above it, and image 134217728 with the page below it (the three jumps and the call are relative to the page)
        Assert.Equal("5051528B8B740400008D817412000083EC200F1104240F114C24105150E8EEBA76FC590F2F81A01200000F1004240F104C24108D6424205A5958730D8B442420F30F7E00E9052C79FCE9FF2D79FC", Convert.ToHexString(DoomedStrike.Known.Code(4194304, 67108864)));
        Assert.Equal("5051528B8B740400008D817412000083EC200F1104240F114C24105150E8EEBA3604590F2F81A01200000F1004240F104C24108D6424205A5958730D8B442420F30F7E00E9052C3904E9FF2D3904", Convert.ToHexString(DoomedStrike.Known.Code(134217728, 67108864)));
        Assert.Equal(DoomedStrike.Size, DoomedStrike.Known.Code(0, 0).Length);
        Assert.Equal(LogLock.Known.ExeSha256, DoomedStrike.Known.ExeSha256);
        Assert.Equal(5, DoomedStrike.Known.Checks.Length);
    }

    [Fact]
    public void TheRealChecksPutTheSiteAtTheTwoReplacedInstructionsAndSkipWhereTheGameJumpsPastTheStrike()
    {
        var known = DoomedStrike.Known;
        var (at, expected) = known.Checks[0];
        var bytes = H(expected);
        // the jnb (offset 13) into the site and the jb (offset 20) to the skip, both from the first check's own bytes
        Assert.Equal(known.Site, at + 26);
        Assert.Equal(known.Site, at + 15 + bytes[14]);
        Assert.Equal(H("0F 82"), bytes[20..22]);
        Assert.Equal(known.Skip, unchecked(at + 26 + BitConverter.ToUInt32(bytes, 22)));
        Assert.Equal(known.Skip, known.Checks[1].At);
        // the two replaced instructions (mov eax, [esp+32]; movq xmm0, [eax]) are the 8 bytes the routine repeats, and the next instruction starts at Back
        Assert.Equal(H("8B 44 24 20 F3 0F 7E 00"), bytes[26..34]);
        Assert.Equal(known.Site + 8, known.Back);
        // the animal is read from the character in ebx at +1140, as the game does right after the site
        Assert.Equal(H("8B 9B 74 04 00 00"), bytes[37..43]);
        // the sum: its start and its return that removes its one argument; the game's own comparison reaches it by the same call
        Assert.Equal(known.Damage, known.Checks[2].At);
        Assert.Equal(H("C2 04 00"), H(known.Checks[3].Expected)[^3..]);
        Assert.Equal(known.Damage, unchecked(known.Checks[4].At + 25 + BitConverter.ToUInt32(H(known.Checks[4].Expected), 21)));
    }

    [Fact]
    public void TheRoutineCallsTheSumRepeatsTheReplacedBytesAndHasTwoExits()
    {
        var known = DoomedStrike.Known;
        foreach (var image in new[] { Image, 134217728u })
        {
            var code = known.Code(image, Page);
            Assert.Equal(image + known.Damage, unchecked(Page + 34 + BitConverter.ToUInt32(code, 30)));
            // jae (offset 58, displacement 13) lands on the jump past the strike at 73; the jump before it goes back
            Assert.Equal(H("73 0D"), code[58..60]);
            Assert.Equal(73, 60 + code[59]);
            Assert.Equal(H("8B 44 24 20 F3 0F 7E 00"), code[60..68]);
            Assert.Equal(image + known.Back, unchecked(Page + 73 + BitConverter.ToUInt32(code, 69)));
            Assert.Equal(image + known.Skip, unchecked(Page + 78 + BitConverter.ToUInt32(code, 74)));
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
        Assert.Equal([Page, Image + known.Site], game.Writes.Select(w => w.Address));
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
        Assert.Equal([Page, Image + known.Site], game.Writes.Select(w => w.Address));
        Assert.Contains("The game's doomed strike patch is applied", log.Seen);
    }

    [Theory]
    [InlineData(Image)] // the page above the image
    [InlineData(134217728u)] // the page below the image
    public void OnTheExpectedBytesTheSitePointsAtTheRoutineAndOnlyItsEightBytesChange(uint image)
    {
        var game = Game(image);
        var before = game.Memory.ToArray();
        Assert.Null(Strike.Apply(game));
        Assert.Equal([Page, image + 6030], game.Writes.Select(w => w.Address));
        Assert.Equal(Strike.Code(image, Page), game.Writes[0].Bytes);
        Assert.Equal(8, game.Writes[1].Bytes.Length);
        Assert.Equal(DoomedStrike.Size, game.Allocated);
        var site = game.Read(image + 6030, 8)!;
        Assert.Equal(game.Writes[1].Bytes, site);
        Assert.Equal(233, site[0]);
        Assert.Equal(Page, unchecked(image + 6035 + BitConverter.ToUInt32(site, 1)));
        Assert.Equal(H("909090"), site[5..]);
        // a jump to the page and three filler bytes; nothing else changed in the image
        var after = game.Memory;
        for (var i = 0; i < before.Length; i++) if (i is < 6030 or > 6037) Assert.Equal(before[i], after[i]);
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
        // the site now jumps to the page, so the first check no longer matches
        Assert.Equal("check 1 holds other values", Strike.Apply(game));
        Assert.Equal(2, game.Writes.Count);
        Assert.Equal(DoomedStrike.Size, game.Allocated);
        Assert.Equal(memory, game.Memory);
    }

    [Fact]
    public void NoMemoryAndAFailedWriteAreReportedAndTheSiteKeepsItsBytes()
    {
        var noPage = Game();
        noPage.CanAllocate = false;
        var noRoutine = Game();
        noRoutine.WritesAllowed = 0;
        var noJump = Game();
        noJump.WritesAllowed = 1; // the routine is written, the site is not
        foreach (var (game, why) in new[] { (noPage, "no memory could be allocated in the game"), (noRoutine, "the routine could not be written"), (noJump, "the jump to the routine could not be written") })
        {
            var site = game.Read(Image + 6030, 8);
            Assert.Equal(why, Strike.Apply(game));
            Assert.Equal(site, game.Read(Image + 6030, 8));
        }
        Assert.Empty(noPage.Writes);
        Assert.Empty(noRoutine.Writes);
        Assert.Equal([Page], noJump.Writes.Select(w => w.Address));
    }

    [Fact]
    public void TheOutcomeIsLoggedAndTheLogLockIsIndependent()
    {
        var game = Game();
        var log = new GooseCallTests.Lines();
        Strike.ApplyAndLog(game, log);
        Assert.Equal(["The game's doomed strike patch is applied"], log.Seen);

        var refused = Game();
        refused.Memory[6400]++;
        log = new GooseCallTests.Lines();
        Strike.ApplyAndLog(refused, log);
        Assert.True(Synthetic.ApplyAndResume(refused, log));
        Assert.Empty(refused.Writes.Where(w => w.Address == Image + 6030));
        Assert.Equal(["The game's doomed strike patch is not applied, the game starts without it: check 5 holds other values", "The game's log lock is applied"], log.Seen);
    }
}
