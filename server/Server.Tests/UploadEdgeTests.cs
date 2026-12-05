using Microsoft.AspNetCore.Http;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The community upload when the body breaks half way and when a kept zip can no longer be read.</summary>
public class UploadEdgeTests : StateTestBase
{
    const string Steam = "76561190000000000";  // the one TestZip.Own claims

    sealed class Breaking(Exception why) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw why;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw why;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    long player;
    Uploads uploads = null!;

    public UploadEdgeTests()
    {
        state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false);
        player = state.Store.NextServerId();
        state.CreateAccount(player, "player", Steam);
        uploads = new Uploads(state, tmp) { MinFreeBytes = 0 };
    }

    [Fact]
    public async Task APartThatDoesNotArriveWholeIsRefusedAndTheSamePartMayBeSentAgain()
    {
        var zip = File.ReadAllBytes(TestZip.Own().Write(tmp, "own.zip"));
        var id = uploads.Start(player)!;
        var broken = await uploads.Part(player, id, 0, new Breaking(new IOException("connection reset")));
        Assert.Equal((400, "invalid", "Part 0 did not arrive whole. Send it again."), (broken.Status, broken.Kind, broken.Message));
        var again = await uploads.Part(player, id, 0, new MemoryStream(zip));
        Assert.Equal((200, "received"), (again.Status, again.Kind));
        Assert.Equal("review", (await uploads.Finish(player, id)).Kind);
    }

    [Fact]
    public async Task AChunkedPartOverTheRequestLimitEndsTheUpload()
    {
        var id = uploads.Start(player)!;
        var over = await uploads.Part(player, id, 0, new Breaking(new BadHttpRequestException("too large", 413)));
        Assert.Equal((413, "too_large"), (over.Status, over.Kind));
        Assert.Equal(404, (await uploads.Part(player, id, 0, new MemoryStream([1, 2, 3]))).Status);  // dropped: its id is no more
        Assert.NotNull(uploads.Start(player));  // and the account's slot is free
    }

    [Fact]
    public async Task AKeptZipThatCannotBeReadAnyMoreIsStillListedForTheOperatorWithoutItsDetails()
    {
        var id = uploads.Start(player)!;
        await uploads.Part(player, id, 0, new MemoryStream(File.ReadAllBytes(TestZip.Own().Write(tmp, "own.zip"))));
        Assert.Equal("review", (await uploads.Finish(player, id)).Kind);
        var listed = Assert.Single(uploads.List());
        Assert.NotNull(listed.Handle);
        File.WriteAllText(Directory.GetFiles(Path.Combine(tmp, "restores", player.ToString()), "*.zip").Single(), "not a zip any more");
        var broken = Assert.Single(uploads.List());
        Assert.Equal((listed.Id, listed.Account, null, false), (broken.Id, broken.Account, broken.Handle, broken.SteamMatch));
    }
}
