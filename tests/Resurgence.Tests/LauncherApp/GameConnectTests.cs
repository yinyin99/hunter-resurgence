using System.Text.RegularExpressions;
using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>#1150: the game's connect result read from a fake game memory (read-only), and the PC's WinHTTP setup.</summary>
public class GameConnectTests
{
    internal const uint Image = 4194304, Client = 268435456, Connection = 268500000, GameClient = 268600000;

    /// <summary>A game's memory as 4-byte values by address: the pointers from the image base to the game client, its connect status and Windows error. A missing address cannot be read; every read is counted.</summary>
    internal sealed class Fake
    {
        public readonly Dictionary<uint, uint> Values = [];
        public int Reads;
        public Exception? Throws;

        public Fake(int? status = 0, uint error = 0)
        {
            var known = GameConnect.Known;
            (Values[Image + known.Client], Values[Client + known.Connection], Values[Connection + known.GameClient]) = (Client, Connection, GameClient);
            if (status is { } s) (Values[GameClient + known.Status], Values[GameClient + known.Status + 4]) = (unchecked((uint)s), error);
        }

        public byte[]? Read(uint address, int count)
        {
            Reads++;
            if (Throws is { } e) throw e;
            var bytes = new List<byte>();
            for (var at = address; at < address + count; at += 4)
                if (Values.TryGetValue(at, out var v)) bytes.AddRange(BitConverter.GetBytes(v));
                else return null;
            return [.. bytes];
        }

        /// <summary>A game reading this memory, which has exited once <paramref name="exited"/> says so (by default at once).</summary>
        public GameProcess Game(Func<bool>? exited = null, uint image = Image) => new(() => true, () => exited is null || exited() ? 0 : null) { Image = image, Read = Read };
    }

    [Theory]
    [InlineData(0, 12175u, "status 0, Windows error 12175 (secure failure)", "12175 secure failure")]
    [InlineData(0, 12007u, "status 0, Windows error 12007 (name not resolved)", "12007 name not resolved")]
    [InlineData(0, 12029u, "status 0, Windows error 12029 (cannot connect)", "12029 cannot connect")]
    [InlineData(0, 12345u, "status 0, Windows error 12345", "12345")]
    [InlineData(200, 0u, "status 200", null)]
    [InlineData(403, 0u, "status 403", null)]
    public void TheResultIsReadThroughThePointersAndNamed(int status, uint error, string text, string? errorText)
    {
        var read = GameConnect.Known.Read(new Fake(status, error).Game());
        Assert.Equal(new ConnectResult(status, error), read);
        Assert.Equal((text, errorText), (read!.Text, read.ErrorText));
    }

    [Fact]
    public void TheRealOffsetsAreTheGameClientsStatusAndErrorBesideIt()
    {
        // as decimal offsets, like the patches' constants: the client pointer, the connection and the game client, then the request's status (the error follows it)
        Assert.Equal(new GameConnect(16310264, 216, 328, 628), GameConnect.Known);
        Assert.Equal(TimeSpan.FromSeconds(90), GameConnect.Within);
    }

    // before the connect (both 0), a null or implausible pointer on the way, memory that cannot be read or a reader that throws: nothing, never an exception
    [Theory]
    [InlineData("initial")]
    [InlineData("client null")]
    [InlineData("connection null")]
    [InlineData("game client null")]
    [InlineData("game client low")]
    [InlineData("game client high")]
    [InlineData("status unreadable")]
    [InlineData("client unreadable")]
    [InlineData("throws")]
    public void NoValidChainIsNoResult(string why)
    {
        var known = GameConnect.Known;
        var fake = new Fake(why == "status unreadable" ? null : 0);
        switch (why)
        {
            case "client null": fake.Values[Image + known.Client] = 0; break;
            case "connection null": fake.Values[Client + known.Connection] = 0; break;
            case "game client null": fake.Values[Connection + known.GameClient] = 0; break;
            case "game client low": fake.Values[Connection + known.GameClient] = 65535; break;
            case "game client high": fake.Values[Connection + known.GameClient] = 4294901760u; break;
            case "client unreadable": fake.Values.Remove(Image + known.Client); break;
            case "throws": fake.Throws = new InvalidOperationException("the process is gone"); break;
        }
        if (why != "initial" && why != "status unreadable" && why != "throws") (fake.Values[GameClient + known.Status], fake.Values[GameClient + known.Status + 4]) = (0, 12175);
        Assert.Null(known.Read(fake.Game()));
        Assert.True(fake.Reads > 0);
    }

    // a game without a reader (any exe but the known one is started as it is) or whose image base is not known: not one read
    [Fact]
    public void AGameWithoutReaderOrImageIsNeverRead()
    {
        var fake = new Fake(0, 12175);
        Assert.Null(GameConnect.Known.Read(new GameProcess(() => true, () => 0)));
        Assert.Null(GameConnect.Known.Read(fake.Game(image: 0)));
        Assert.Equal(0, fake.Reads);
    }

    /// <summary>An injected clock: each wait between two reads moves it on by <paramref name="step"/>.</summary>
    sealed class Clock(TimeSpan step)
    {
        public TimeSpan Now;
        public int Waits;
        public Task Wait()
        {
            Waits++;
            Now += step;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task TheReadStopsWithTheFirstResult()
    {
        var fake = new Fake();
        var clock = new Clock(TimeSpan.FromMilliseconds(250));
        var game = fake.Game(() => false);
        var watch = GameConnect.Known.WatchAsync(game, () => clock.Now, () =>
        {
            // the game's request fails between the third and the fourth read
            if (clock.Waits == 2) fake.Values[GameClient + GameConnect.Known.Status + 4] = 12175;
            return clock.Wait();
        });
        Assert.Equal(new ConnectResult(0, 12175), await watch);
        Assert.Equal(3, clock.Waits);
    }

    [Fact]
    public async Task TheReadStopsWhenTheGameExits()
    {
        var fake = new Fake { Values = { [Image + GameConnect.Known.Client] = 0 } };
        var clock = new Clock(TimeSpan.FromMilliseconds(250));
        Assert.Null(await GameConnect.Known.WatchAsync(fake.Game(() => clock.Waits >= 4), () => clock.Now, clock.Wait));
        Assert.Equal(4, clock.Waits);
        Assert.Equal(5, fake.Reads); // one read of the first pointer per poll, the last after the exit
    }

    [Fact]
    public async Task TheReadStopsAtItsTimeLimit()
    {
        var fake = new Fake();
        var clock = new Clock(TimeSpan.FromSeconds(30));
        Assert.Null(await GameConnect.Known.WatchAsync(fake.Game(() => false), () => clock.Now, clock.Wait));
        // reads at 0, 30, 60 and 90 s: then the limit holds
        Assert.Equal(3, clock.Waits);
        Assert.Equal(TimeSpan.FromSeconds(90), clock.Now);
    }

    [Theory]
    [InlineData(1, 2720, null, "proxy none; DefaultSecureProtocols 64-bit 2720, 32-bit not set")]
    [InlineData(3, null, 2048, "proxy named; DefaultSecureProtocols 64-bit not set, 32-bit 2048")]
    [InlineData(4, null, null, "proxy kind 4; DefaultSecureProtocols 64-bit not set, 32-bit not set")]
    [InlineData(null, null, null, "proxy unknown; DefaultSecureProtocols 64-bit not set, 32-bit not set")]
    public void TheWinHttpSetupIsTheProxysKindAndTwoNumbers(int? access, int? protocols64, int? protocols32, string text) =>
        Assert.Equal(text, WinHttpSetup.Text(access, protocols64, protocols32));

    // this PC's own setting through the real calls: words and numbers only, never a proxy's name or bypass list
    [Fact]
    public void ThisPcsWinHttpSetupHoldsNoName() =>
        Assert.Matches(new Regex(@"^proxy (none|named|unknown|kind \d+); DefaultSecureProtocols 64-bit (-?\d+|not set), 32-bit (-?\d+|not set)$"), WinHttpSetup.Describe());
}
