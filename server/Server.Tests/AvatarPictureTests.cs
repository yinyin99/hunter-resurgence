using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Replay;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The game draws an avatar from `/media/avatar/256/&lt;id&gt;.png` (game web host) or `/256/&lt;id&gt;.png` (avatar host): the operator's `avatar-&lt;id&gt;.png` for an id of the list, the default avatar's for a missing one. An uploaded avatar's thumbnail and the grey avatar are answered the same way,
/// and the links of a reply to the original's avatar host are this server's own (#1132).</summary>
public class AvatarPictureTests : StateTestBase, IAsyncLifetime
{
    const string Web = "game_web.test", Avatar = "avatar.test";
    static readonly byte[] Listed = [1, 2, 3], Default = [9, 9], Jpeg = [255, 216, 255, 224, 1, 2];
    readonly string images, uploads;
    readonly HarTable table = new();
    Game game = null!;
    Loopback server = null!;

    public AvatarPictureTests()
    {
        images = Directory.CreateDirectory(Path.Combine(tmp, "images")).FullName;
        uploads = Directory.CreateDirectory(Path.Combine(tmp, "avatar-uploads", "242")).FullName;
    }

    public async ValueTask InitializeAsync()
    {
        state = new State(Db, Py.DumpBytes(Fixtures.CONNECT), BASE, ICON, APP, LOCALE, TEXTURES,
            avatars: (JsonArray)JsonNode.Parse("""[{"id": 1000000, "url": "https://avatar.test/256/1000000.png"}, {"id": 1000002, "url": "https://avatar.test/256/1000002.png"}, {"id": 1000003, "url": "https://avatar.test/256/1000003.png"}]""")!);
        var cfg = new JsonObject(HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test")))) { ["images_dir"] = images, ["avatar_uploads_dir"] = Path.GetDirectoryName(uploads) };
        File.WriteAllBytes(Path.Combine(images, "avatar-1000000.png"), Default);
        File.WriteAllBytes(Path.Combine(images, "avatar-1000002.png"), Listed);
        File.WriteAllBytes(Path.Combine(images, "avatar-1000001.png"), [7]);  // not in the list
        File.WriteAllBytes(Path.Combine(tmp, "secret.png"), [5]);
        File.WriteAllBytes(Path.Combine(uploads, "12345.jpg"), Jpeg);
        File.WriteAllBytes(Path.Combine(uploads, "777.jpg"), [0x89, (byte)'P', (byte)'N', (byte)'G']);  // a saved copy that is no JPEG
        game = new Game(table, cfg, state, Path.Combine(tmp, "mirror"));
        server = await Loopback.StartAsync(game);
    }

    protected override ValueTask StopServersAsync() => server.DisposeAsync();

    Task<Reply> Get(string host, string path) => server.SendAsync("GET", host, path, []);

    [Fact]
    public async Task AListedAvatarIsItsPictureOnBothHosts()
    {
        foreach (var (host, path) in new[] { (Web, "/media/avatar/256/1000002.png"), (Avatar, "/256/1000002.png") })
        {
            var reply = await Get(host, path);
            Assert.Equal(200, reply.Status);
            Assert.Contains(("Content-Type", "image/png"), reply.Headers);
            Assert.Equal(Listed, reply.Body);
        }
    }

    [Fact]
    public async Task AnUploadedAvatarIsTheSavedCopyOnBothHostsAndTheDefaultPictureWhereThereIsNone()
    {
        foreach (var (host, path) in new[] { (Web, "/media/avatar/uploads/thumb/242x242/12345.jpg"), (Avatar, "/uploads/thumb/242x242/12345.jpg?9f3a"), (Web, "/media/avatar/uploads/thumb/242x242/12345.jpg?v=2") })
        {
            var reply = await Get(host, path);
            Assert.Equal(200, reply.Status);
            Assert.Contains(("Content-Type", "image/jpeg"), reply.Headers);
            Assert.Equal(Jpeg, reply.Body);
        }
        foreach (var uid in new[] { "12346", "777" })  // no copy; a copy that is no JPEG
        {
            var reply = await Get(Web, $"/media/avatar/uploads/thumb/242x242/{uid}.jpg");
            Assert.Equal(200, reply.Status);
            Assert.Contains(("Content-Type", "image/png"), reply.Headers);
            Assert.Equal(Default, reply.Body);
        }
    }

    [Fact]
    public async Task TheGreyAvatarIsItsStockCopyElseTheDefaultPicture()
    {
        Assert.Equal(Default, (await Get(Web, "/media/avatar/256/avatar_grey.jpg")).Body);  // no stock copy yet
        var stock = Directory.CreateDirectory(Path.Combine(images, "avatars", "256")).FullName;
        File.WriteAllBytes(Path.Combine(stock, "avatar_grey.jpg"), Jpeg);
        foreach (var (host, path) in new[] { (Web, "/media/avatar/256/avatar_grey.jpg"), (Avatar, "/256/avatar_grey.jpg") })
        {
            var reply = await Get(host, path);
            Assert.Contains(("Content-Type", "image/jpeg"), reply.Headers);
            Assert.Equal(Jpeg, reply.Body);
        }
    }

    /// <summary>The links to the avatar host in a JSON reply, in the forms they are written in: `https://`, `http://`, JSON-escaped (a scheme is required: a protocol-relative address, `wss://` and a typed text stay); the rest of the address (path, query) as it was. A longer name that holds the host,
    /// the host without a path, or its name in a path stay; so does a reply that is no JSON, has no such link, or has no body.</summary>
    [Fact]
    public void TheLinksOfAReplyToTheOriginalsAvatarHostAreThisServersOwn()
    {
        List<(string, string)> json = [("Content-Type", "application/json; charset=utf-8")];
        var body = "{\"a\":\"https://avatar.test/256/1000002.png\",\"b\":\"//avatar.test/uploads/thumb/242x242/12345.jpg?9f\",\"c\":\"https:\\/\\/avatar.test\\/256\\/1000003.png\",\"d\":\"http://AVATAR.test/256/1.png\","
                   + "\"name\":\"Zo\u00eb\",\"e\":\"https://avatar.test.evil.test/256/1.png\",\"f\":\"https://xavatar.test/256/1.png\",\"g\":\"https://avatar.test\",\"h\":\"https://other.test/avatar.test/256/1.png\",\"w\":\"wss://avatar.test/256/1.png\"}";
        var reply = game.OwnAvatars(new(200, json, Encoding.UTF8.GetBytes(body), "har"));
        Assert.Equal("{\"a\":\"https://game_web.test/media/avatar/256/1000002.png\",\"b\":\"//avatar.test/uploads/thumb/242x242/12345.jpg?9f\",\"c\":\"https:\\/\\/game_web.test\\/media\\/avatar\\/256\\/1000003.png\","
                     + "\"d\":\"https://game_web.test/media/avatar/256/1.png\",\"name\":\"Zo\u00eb\",\"e\":\"https://avatar.test.evil.test/256/1.png\",\"f\":\"https://xavatar.test/256/1.png\",\"g\":\"https://avatar.test\","
                     + "\"h\":\"https://other.test/avatar.test/256/1.png\",\"w\":\"wss://avatar.test/256/1.png\"}", Encoding.UTF8.GetString(reply.Body));
        Assert.Equal("har", reply.Source);
        Assert.Equal(json, reply.Headers);
        foreach (var untouched in new[] { new Reply(200, [("Content-Type", "text/html")], Encoding.UTF8.GetBytes(body), "mirror"), new Reply(200, json, "{\"a\":\"https://other.test/x.png\"}"u8.ToArray(), "har"), new Reply(204, json, [], "state") })
            Assert.Same(untouched, game.OwnAvatars(untouched));
    }

    [Fact]
    public void AReplyThatOnlyHasTheHostInUpperCaseIsRewrittenToo() =>
        Assert.Equal("{\"a\":\"https://game_web.test/media/avatar/256/1.png\"}", Encoding.UTF8.GetString(game.OwnAvatars(new(200, [("Content-Type", "application/json")], "{\"a\":\"https://AVATAR.TEST/256/1.png\"}"u8.ToArray(), "har")).Body));

    [Fact]
    public async Task TheAvatarHostsCopyInTheMirrorServesAnUploadAndTheGreyAvatarBeforeTheDefault()
    {
        var folder = Directory.CreateDirectory(Path.Combine(tmp, "mirror", Avatar, "uploads", "thumb", "242x242")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "555.jpg"), Jpeg);
        Directory.CreateDirectory(Path.Combine(tmp, "mirror", Avatar, "256"));
        File.WriteAllBytes(Path.Combine(tmp, "mirror", Avatar, "256", "avatar_grey.jpg"), Jpeg);
        Assert.Equal(Jpeg, (await Get(Web, "/media/avatar/uploads/thumb/242x242/555.jpg")).Body);  // no saved copy: the mirror's
        Assert.Equal(Jpeg, (await Get(Web, "/media/avatar/256/avatar_grey.jpg")).Body);  // no stock copy: the mirror's
        Assert.Equal(Default, (await Get(Web, "/media/avatar/uploads/thumb/242x242/556.jpg")).Body);  // neither: the default
    }

    [Fact]
    public async Task AGameReplyThatNamesTheOriginalsAvatarHostIsAnsweredWithThisServersAddress()
    {
        table.Entries[new("POST", "api.test", "/v1/Page_content/hunterscores", null)] = new(2, "", 200, [("Content-Type", "application/json")],
            "{\"total\":1,\"records\":[{\"user\":{\"handle\":\"x\",\"avatar\":\"https://avatar.test/uploads/thumb/242x242/12345.jpg?9f\"}}]}"u8.ToArray());
        var reply = await server.SendAsync("POST", "api.test", "/v1/Page_content/hunterscores", []);
        Assert.Contains("\"avatar\":\"https://game_web.test/media/avatar/uploads/thumb/242x242/12345.jpg?9f\"", Encoding.UTF8.GetString(reply.Body));
    }

    [Fact]
    public async Task AListedAvatarWithoutAFileIsTheDefaultPicture() => Assert.Equal(Default, (await Get(Web, "/media/avatar/256/1000003.png")).Body);

    [Fact]
    public async Task TheStockCopyServesAnAvatarWithoutAnOperatorFileAndTheSenderIconToo()
    {
        var stock = Directory.CreateDirectory(Path.Combine(images, "avatars", "256")).FullName;
        File.WriteAllBytes(Path.Combine(stock, "1000003.png"), [4, 4]);
        File.WriteAllBytes(Path.Combine(stock, "1000002.png"), [8]);  // the operator's avatar-1000002.png wins
        File.WriteAllBytes(Path.Combine(stock, $"{State.SenderAvatar}.png"), [6, 6]);
        Assert.Equal([4, 4], (await Get(Web, "/media/avatar/256/1000003.png")).Body);
        Assert.Equal(Listed, (await Get(Web, "/media/avatar/256/1000002.png")).Body);
        Assert.Equal([6, 6], (await Get(Web, $"/media/avatar/256/{State.SenderAvatar}.png")).Body);
        Assert.Equal(404, (await Get(Web, "/media/avatar/256/10000001.png")).Status);
    }

    [Fact]
    public void AvatarsAreHandedOutOnThisServersGameHostWhateverHostTheListNames()
    {
        state.CreateAccount(5, "new");
        Assert.Equal($"{BASE}/media/avatar/256/1000000.png", state.Store.AvatarUrl(5));  // the list names avatar.test
        Assert.True(state.SetAvatar(5, 1000002));
        Assert.Equal($"{BASE}/media/avatar/256/1000002.png", state.Store.AvatarUrl(5));
        state.Store.SetAvatar(5, "https://avatar.test/256/1000003.png", null);  // a row from before: the original's address
        Assert.Equal("https://web.test/images/avatars/256/1000003.png", state.AvatarUrl(5, "https://web.test"));  // a page is told the website's copy, never the original's host or the game host
    }

    [Fact]
    public void TheStartMovesASavedAddressOfTheOriginalsHostToThisServer()
    {
        foreach (var id in new[] { 51, 52, 53 }) state.CreateAccount(id, $"p{id}");
        state.Store.SetAvatar(51, "https://avatar.test/256/1000002.png", null);  // the list's own address
        state.Store.SetAvatar(53, "https://other.test/photos/53/avatar.jpg", null);  // not an avatar of the list
        state.MigrateListedAvatarUrls();
        state.MigrateListedAvatarUrls();  // idempotent
        Assert.Equal($"{BASE}/media/avatar/256/1000002.png", state.Store.AvatarUrl(51));
        Assert.Equal($"{BASE}/media/avatar/256/1000000.png", state.Store.AvatarUrl(52));
        Assert.Equal("https://other.test/photos/53/avatar.jpg", state.Store.AvatarUrl(53));
    }

    [Theory]
    [InlineData(Web, "/media/avatar/256/1000001.png")]  // a file, but not an avatar of the list
    [InlineData(Web, "/media/avatar/256/1000004.png")]
    [InlineData(Web, "/media/avatar/256/01000000.png")]
    [InlineData(Web, "/media/avatar/256/..%2Fsecret.png")]
    [InlineData(Web, "/media/avatar/256/%2E%2E/%2E%2E/secret.png")]
    [InlineData(Web, "/media/avatar/256/..\\secret.png")]
    [InlineData(Web, "/media/avatar/256/1000000.png/")]
    [InlineData(Web, "/256/1000000.png")]  // the avatar host's path on the game web host
    [InlineData(Avatar, "/media/avatar/256/1000000.png")]
    [InlineData("web.test", "/media/avatar/256/1000000.png")]
    [InlineData(Web, "/media/avatar/uploads/thumb/242x242/012345.jpg")]  // no leading zero
    [InlineData(Web, "/media/avatar/uploads/thumb/242x242/12345.png")]
    [InlineData(Web, "/media/avatar/uploads/thumb/100x100/12345.jpg")]
    [InlineData(Web, "/media/avatar/uploads/thumb/242x242/..%2F12345.jpg")]
    [InlineData(Web, "/media/avatar/uploads/thumb/242x242/12345.jpg/")]
    [InlineData(Web, "/media/avatar/256/other.jpg")]
    [InlineData(Web, "/uploads/thumb/242x242/12345.jpg")]  // the avatar host's path on the game web host
    [InlineData(Avatar, "/media/avatar/uploads/thumb/242x242/12345.jpg")]
    public async Task AnythingElseIsRefused(string host, string path) => Assert.Equal(404, (await Get(host, path)).Status);
}
