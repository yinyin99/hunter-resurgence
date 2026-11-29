using Resurgence.Launcher;
using static Resurgence.Tests.LauncherApp.LogLockTests;

namespace Resurgence.Tests.LauncherApp;

public class KeyBindingsTests
{
    static byte[] H(string hex) => Convert.FromHexString(hex);

    // a synthetic exe: the read-only data from 1000 to 1500 with the four templates at 1100, 1200, 1300 and 1400, their uses at 200 to 230, the rest zero
    static readonly KeyBindings Synthetic = new("synthetic", Data: 1000, DataSize: 500, Templates: [.. KeyBindings.Known.Templates.Select((t, i) => ((uint)(1100 + 100 * i), (uint)(200 + 10 * i), t.Tail))]);

    static FakeGame Game(uint image = Image)
    {
        var memory = new byte[4096];
        foreach (var (at, push, tail) in Synthetic.Templates)
        {
            ((byte[])[.. H(KeyBindings.Old), .. H(tail), 0]).CopyTo(memory, (int)at);
            ((byte[])[104, .. BitConverter.GetBytes(image + at)]).CopyTo(memory, (int)push);
        }
        return new(image, memory);
    }

    [Theory]
    [InlineData(Image)]
    [InlineData(134217728u)]
    public void AllFourTemplatesCallTheCallbackObjectAndKeepTheirLength(uint image)
    {
        var game = Game(image);
        Assert.Null(Synthetic.Apply(game));
        Assert.Equal(Synthetic.Templates.Select(t => image + t.At), game.Writes.Select(w => w.Address));
        foreach (var (at, _, tail) in Synthetic.Templates)
            Assert.Equal([.. H(KeyBindings.New), .. H(tail), 32, 0], game.Read(image + at, H(KeyBindings.Old).Length + tail.Length / 2 + 1));
        Assert.Equal(0, game.Allocated);
    }

    [Fact]
    public void TheRealTemplatesHaveTheLengthsOfTheGameAndTheReplacementIsOneByteShorter()
    {
        Assert.Equal(43, H(KeyBindings.Old).Length);
        Assert.Equal(42, H(KeyBindings.New).Length);
        Assert.Equal([53, 55, 59, 61], KeyBindings.Known.Templates.Select(t => 43 + t.Tail.Length / 2));
        Assert.Equal(LogLock.Known.ExeSha256, KeyBindings.Known.ExeSha256);
        // the real values on an image built from them
        var memory = new byte[12_000_000];
        foreach (var (at, push, tail) in KeyBindings.Known.Templates)
        {
            ((byte[])[.. H(KeyBindings.Old), .. H(tail), 0]).CopyTo(memory, (int)at);
            ((byte[])[104, .. BitConverter.GetBytes(Image + at)]).CopyTo(memory, (int)push);
        }
        Assert.Null(KeyBindings.Known.Apply(new FakeGame(Image, memory)));
    }

    [Theory]
    [InlineData(1100)] // the first template's first byte
    [InlineData(1252)] // inside the second template's values
    [InlineData(1359)] // the third template's ending zero
    [InlineData(200)] // the first use's push
    [InlineData(234)] // the last use's address
    public void AnotherTemplateOrUseWritesNone(int at)
    {
        var game = Game();
        game.Memory[at]++;
        Assert.NotNull(Synthetic.Apply(game));
        Assert.Empty(game.Writes);
    }

    [Fact]
    public void AFifthTemplateStartInTheDataWritesNone()
    {
        var game = Game();
        H(KeyBindings.Old).CopyTo(game.Memory, 1010);
        Assert.Contains("5 times", Synthetic.Apply(game));
        Assert.Empty(game.Writes);
        // outside the data it does not count
        var outside = Game();
        H(KeyBindings.Old).CopyTo(outside.Memory, 2000);
        Assert.Null(Synthetic.Apply(outside));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void AFailedWriteIsReportedAndTheGameStillStarts(int writes)
    {
        var game = Game();
        game.WritesAllowed = writes;
        Assert.Contains($"template {writes + 1} could not be written", Synthetic.Apply(game));
        Synthetic.ApplyAndLog(game, null);
        Assert.False(game.Killed);
    }

    [Fact]
    public void AReadBackThatDiffersIsReported()
    {
        var game = Game();
        game.Lost = 1;
        Assert.Equal("template 2 reads back otherwise", Synthetic.Apply(game));
    }
}
