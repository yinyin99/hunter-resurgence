using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

public class LogLockTests
{
    internal const uint Image = 4194304, Page = 67108864;
    // a synthetic exe: the writer's table at 64 holds its three entries, the rest is zero
    internal static readonly LogLock Synthetic = new("synthetic", Table: 64, Cleanup: 1000, Write: 2000, Flush: 3000, Lock: 4000, Enter: 5000, Leave: 5004);

    internal static byte[] Le(params uint[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    internal static FakeGame Game(uint image = Image)
    {
        var memory = new byte[8192];
        Le(image + 1000, image + 2000, image + 3000).CopyTo(memory, 64);
        return new(image, memory);
    }

    [Fact]
    public void OnTheExpectedBytesTheTablePointsAtTheTwoFunctionsAndTheGameResumes()
    {
        var game = Game();
        Assert.True(Synthetic.ApplyAndResume(game, null));
        Assert.Equal([Page, Image + 68], game.Writes.Select(w => w.Address));
        Assert.Equal(Synthetic.Code(Image), game.Writes[0].Bytes);
        Assert.Equal(Le(Page, Page + LogLock.FlushAt), game.Writes[1].Bytes);
        Assert.Equal(Le(Image + 1000, Page, Page + 44), game.Read(Image + 64, 12));
        Assert.True(game.Resumed);
    }

    // #1057: a start Windows refuses is logged with the Windows error (number and text) and the error is kept for the dialog
    [Fact]
    public void ARefusedCreateProcessLogsTheWindowsErrorAndKeepsIt()
    {
        var log = new GooseCallTests.Lines();
        GameProcess.StartError = 0;
        Assert.Null(SuspendedProcess.Create(new System.Diagnostics.ProcessStartInfo(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe")), log));
        Assert.Equal(2, GameProcess.StartError); // ERROR_FILE_NOT_FOUND
        Assert.Contains(log.Seen, l => l.StartsWith("CreateProcess failed: Windows error 2, "));
    }

    [Theory]
    [InlineData(64)] // the cleanup entry
    [InlineData(68)] // the write entry
    [InlineData(72)] // the flush entry
    public void AnyOtherValueInTheTableWritesNothingAndTheGameStillStarts(int at)
    {
        var game = Game();
        game.Memory[at + 1]++;
        Assert.True(Synthetic.ApplyAndResume(game, null));
        Assert.Empty(game.Writes);
        Assert.Equal(0, game.Allocated);
        Assert.True(game.Resumed);
    }

    [Fact]
    public void AnUnreadableGameNoMemoryOrAFailedWriteLeavesTheTableAndTheGameStillStarts()
    {
        var unknownImage = new FakeGame(0, new byte[8192]);
        var noPage = Game();
        noPage.CanAllocate = false;
        var noWrite = Game();
        noWrite.WritesAllowed = 0;
        var tableOutside = Synthetic with { Table = 8190 };
        foreach (var (patch, game) in new[] { (Synthetic, unknownImage), (Synthetic, noPage), (Synthetic, noWrite), (tableOutside, Game()) })
        {
            Assert.NotNull(patch.Apply(game));
            Assert.Empty(game.Writes);
            Assert.True(patch.ApplyAndResume(game, null));
            Assert.True(game.Resumed);
        }
    }

    [Fact]
    public void TheFunctionsTakeTheLockAroundTheOriginalEntriesAtAnyBase()
    {
        // push ecx; push lock; call [Enter]; pop ecx; push [esp+8] twice; mov eax, Write; call eax; push eax; push lock; call [Leave]; pop eax; ret 8
        // push ecx; push lock; call [Enter]; pop ecx; mov eax, Flush; call eax; push lock; call [Leave]; ret
        Assert.Equal("5168E0E41801FF1540A1D50059FF742408FF742408B800F25900FFD05068E0E41801FF1550A1D50058C20800"
            + "5168E0E41801FF1540A1D50059B890EF5900FFD068E0E41801FF1550A1D500C3", Convert.ToHexString(LogLock.Known.Code(4194304)));
        Assert.Equal("5168E0E4AD01FF1540A16A0159FF742408FF742408B800F2EE00FFD05068E0E4AD01FF1550A16A0158C20800"
            + "5168E0E4AD01FF1540A16A0159B890EFEE00FFD068E0E4AD01FF1550A16A01C3", Convert.ToHexString(LogLock.Known.Code(13959168)));
        Assert.Equal(LogLock.FlushAt, LogLock.Known.Code(0).Length - 32);
    }

    [Fact]
    public void TheExeIsKnownByItsSha256()
    {
        using var dir = new TempDir("loglock-");
        var exe = Path.Combine(dir.Path, "client.exe");
        File.WriteAllText(exe, "abc");
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("abc"u8)), LogLock.Sha256(exe));
        Assert.Null(LogLock.Sha256(Path.Combine(dir.Path, "missing.exe")));
        Assert.Matches("^[0-9a-f]{64}$", LogLock.Known.ExeSha256);
    }

    internal sealed class FakeGame(uint image, byte[] memory) : ISuspendedGame
    {
        public byte[] Memory => memory;
        public List<(uint Address, byte[] Bytes)> Writes { get; } = [];
        public bool CanAllocate { get; set; } = true;
        /// <summary>How many writes succeed; every later one fails.</summary>
        public int WritesAllowed { get; set; } = int.MaxValue;
        public int Allocated { get; private set; }
        public bool Resumed { get; private set; }
        public bool Killed { get; private set; }
        /// <summary>The allocated page's bytes (every allocation returns <see cref="Page"/>).</summary>
        public byte[] PageMemory { get; } = new byte[4096];
        /// <summary>The address every allocation returns (and the page's memory is read and written at); <see cref="Page"/> unless a test places the page elsewhere.</summary>
        public uint PageAt { get; set; } = Page;
        /// <summary>The index of a write that reports success but does not land, so that reading it back differs; null: every write lands.</summary>
        public int? Lost { get; set; }
        /// <summary>Thrown by every read: a game whose memory cannot be read at all.</summary>
        public Exception? Throws { get; set; }
        /// <summary>The game cannot be resumed.</summary>
        public bool ResumeFails { get; set; }
        public uint Image => image;

        /// <summary>Every read asked for, in order: the address and the count.</summary>
        public List<(uint Address, int Count)> Reads { get; } = [];

        public byte[]? Read(uint address, int count)
        {
            Reads.Add((address, count));
            return Throws is { } e ? throw e
                : address >= PageAt && address - PageAt + count <= PageMemory.Length ? PageMemory[(int)(address - PageAt)..][..count]
                : image != 0 && address >= image && address - image + count <= memory.Length ? memory[(int)(address - image)..][..count] : null;
        }

        public bool Write(uint address, byte[] bytes)
        {
            if (Writes.Count >= WritesAllowed) return false;
            Writes.Add((address, bytes));
            if (Writes.Count - 1 == Lost) return true;
            if (address >= PageAt && address - PageAt + bytes.Length <= PageMemory.Length) bytes.CopyTo(PageMemory, address - PageAt);
            else if (address >= image && address - image + bytes.Length <= memory.Length) bytes.CopyTo(memory, address - image);
            return true;
        }

        /// <summary>Whether the last allocation asked for a writable page.</summary>
        public bool LastWritable { get; private set; }

        public uint Allocate(int size, bool writable = false)
        {
            Allocated += size;
            LastWritable = writable;
            return CanAllocate ? PageAt : 0;
        }

        public bool Resume() => Resumed = !ResumeFails;
        public void Kill() => Killed = true;
    }
}
