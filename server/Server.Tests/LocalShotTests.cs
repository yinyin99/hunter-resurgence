using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Replay;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The trophy shots a player sends from the game's folder on the PC (#637): the file's name and picture are checked, a file is the picture of one of the player's own kills with no picture, and everything else is kept for the operator or refused.
/// The players, kills and files are invented: the rabbit and the dog of the test catalogue, in its one reserve.</summary>
public class LocalShotTests : StateTestBase, IAsyncLifetime
{
    const long A = 2_000_000_101, B = 2_000_000_102;
    const string Reserve = "Test Reserve";
    static readonly DateTime Rabbit = new(2026, 11, 29, 17, 52, 1, DateTimeKind.Utc), Dog = new(2026, 11, 29, 20, 10, 40, DateTimeKind.Utc);
    static readonly JsonObject Cfg = new(HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test")))) { ["upload_min_free_bytes"] = 0L };
    Loopback server = null!;
    string cookie = "";

    public async ValueTask InitializeAsync()
    {
        state = new State(Db, Py.DumpBytes(Fixtures.CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false) { Clock = () => new DateTimeOffset(Dog.AddHours(2)).ToUnixTimeSeconds() };
        state.CreateAccount(A, "alpha", "76561190000000001");
        state.CreateAccount(B, "bravo", "76561190000000002");
        var table = new HarTable();
        table.Entries[new("POST", "gameserver.test", Replay.CONNECT, null)] = new Hit(2, "", 200, [], "{}"u8.ToArray());
        server = await Loopback.StartAsync(new Game(table, Cfg, state, tmp), tmp);
        cookie = state.Store.CreateWebSession(A, TimeSpan.FromDays(1));
    }

    protected override ValueTask StopServersAsync() => server.DisposeAsync();

    static byte[] Seg(byte marker, params byte[] body) => [0xFF, marker, (byte)((body.Length + 2) >> 8), (byte)(body.Length + 2), .. body];

    static readonly byte[] GameJfif = [.. "JFIF"u8.ToArray(), 0, 1, 1, 1, 0, 72, 0, 72, 0, 0];

    /// <summary>A picture with what the game's encoder writes (a JFIF 1.1 header at 72 dpi, its two quantization tables, a 4:2:0 frame of the size, four Huffman tables in its order, the scan of three components) around scan data that no decoder
    /// would show; each other argument is one way a picture of another program differs: `before` and `after` are segments put before and after the JFIF header, `trailing` bytes after the end marker.</summary>
    static byte[] Jpeg(int width = 1600, int height = 900, byte fill = 1, byte[]? jfif = null, byte[]? luma = null, byte[]? chroma = null, byte[]? components = null, byte[]? before = null, byte[]? after = null,
                       byte[]? trailing = null, byte frame = 0xC0, byte[]? huffmanIds = null)
    {
        var ids = huffmanIds ?? [0x00, 0x10, 0x01, 0x11];
        List<byte> b = [0xFF, 0xD8, .. before ?? []];
        b.AddRange(Seg(0xE0, jfif ?? GameJfif));
        b.AddRange(after ?? []);
        b.AddRange(Seg(0xDB, luma ?? ShotJpeg.Luma));
        b.AddRange(Seg(0xDB, chroma ?? ShotJpeg.Chroma));
        b.AddRange(Seg(frame, [8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, .. components ?? [3, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1]]));
        foreach (var id in ids) b.AddRange(Seg(0xC4, [id, 1, .. new byte[15], 0]));  // one code of one bit for the symbol 0
        b.AddRange(Seg(0xDA, 3, 1, 0x00, 2, 0x11, 3, 0x11, 0, 63, 0));
        b.AddRange([fill, 0x34, 0xFF, 0x00, 0x56, 0xFF, 0xD9, .. trailing ?? []]);
        return [.. b];
    }

    /// <summary>The game's file name for a shot taken at `utc` on a PC whose clock is `zoneMinutes` ahead of UTC, `after` later than the kill.</summary>
    static string Name(DateTime utc, string species, int zoneMinutes = 60, string reserve = Reserve, int after = 40) =>
        $"{utc.AddMinutes(zoneMinutes).AddSeconds(after):yyyy-MM-dd HHmm} - {reserve} - {species} (1.0).jpg";

    /// <summary>A kill made here: its rows as a harvest leaves them (the species' catalogue id, the reserve and the time of the page).</summary>
    void Kill(long account, long id, int species, DateTime at, int reserve = 2, double score = 38.0)
    {
        using var con = state.Store.Open(account);
        con.Exec("INSERT INTO kills (account_id, kill_id, individual, species, harvest) VALUES ($a, ?, ?, ?, ?)", id, id, species, $$"""{"event": 3, "individual": {{id}}, "extended_species": {{species}}}""");
        con.Exec("INSERT INTO harvests (account_id, kill_id, body) VALUES ($a, ?, ?)", id, $$"""{"expedition_id": 1, "reserve_id": {{reserve}}, "species": {{species}}, "score": {{score}}, "timestamp": "{{at:yyyy-MM-dd'T'HH:mm:ss'Z'}}"}""");
    }

    /// <summary>A kill of a hunt a restore saved (`Public_user/expedition` as saved), with the photo link the official host held.</summary>
    void Saved(long account, long id, string species, DateTime at, string photo = "https://photos.example/k/1.jpg")
    {
        using var con = state.Store.Open(account);
        var body = """{"kills": [{"id": ID, "speciesName": "SPECIES", "kill": {"score": 120.5, "confirmTs": TS, "photo": "PHOTO"}, "hits": [], "expedition": [{"id": 9100, "reserve": 2}]}], "expedition": {"id": 9100, "reserve": 2}}"""
            .Replace("ID", id.ToString()).Replace("SPECIES", species).Replace("TS", new DateTimeOffset(at).ToUnixTimeSeconds().ToString()).Replace("PHOTO", photo);
        con.Exec("INSERT INTO extras (account_id, path, body) VALUES ($a, ?, ?)", $"Public_user_expedition__user_id=1__expedition_id={id}.json", body);
    }

    string[] Stored(long account)
    {
        var dir = Path.Combine(tmp, "photos", account.ToString());
        return Directory.Exists(dir) ? Directory.GetFiles(dir) : [];
    }

    JsonArray Gallery(long account) => state.PublicGallery(account, 1, "https://web.test", account)["rows"]!.AsArray();

    (int Status, string Kind) Send(long account, string name, byte[] data)
    {
        var o = state.AddLocalShot(account, name, data);
        return (o.Status, o.Kind);
    }

    static string Kinds(params (int Status, string Kind)[] r) => string.Join(", ", r.Select(x => $"{x.Status} {x.Kind}"));

    [Fact]
    public void TestAFileNameGivesItsLocalMinuteReserveAndAnimalAndNothingElseIsAName()
    {
        var shot = State.ParseShotName("2026-11-29 1852 - Logger's Point - Cottontail Rabbit (38.0).jpg")!;
        Assert.Equal((new DateTime(2026, 11, 29, 18, 52, 0), "Logger's Point", "Cottontail Rabbit"), (shot.Local, shot.Reserve, shot.Species));
        Assert.Equal("Polar Bear", State.ParseShotName("2026-12-04 0005 - Whiterime Ridge - Polar Bear ().jpg")!.Species);  // no score
        Assert.Equal("Mule Deer (Non-Typical)", State.ParseShotName("2026-12-04 1615 - Val-des-Bois - Mule Deer (Non-Typical) (251.3).JPG")!.Species);  // the last brackets are the score
        Assert.Null(State.ParseShotName("2026-11-29 1852 - Logger's Point - Cottontail Rabbit (38.0)_croppedthumbnail.jpg"));
        Assert.Null(State.ParseShotName("2026-13-29 1852 - Logger's Point - Cottontail Rabbit (38.0).jpg"));  // no such day
        Assert.Null(State.ParseShotName("2026-11-29 2560 - Logger's Point - Cottontail Rabbit (38.0).jpg"));  // no such minute
        Assert.Null(State.ParseShotName("2026-11-29 1852 - Logger's Point - Cottontail Rabbit.jpg"));
        Assert.Null(State.ParseShotName("2026-11-29 1852 - Logger's Point - Cottontail Rabbit (38.0).png"));
        Assert.Null(State.ParseShotName("../2026-11-29 1852 - Logger's Point - Cottontail Rabbit (38.0).jpg"));
        Assert.Null(State.ParseShotName(@"2026-11-29 1852 - a\b - Cottontail Rabbit (38.0).jpg"));
        Assert.Null(State.ParseShotName("2026-11-29 1852 - " + new string('x', 200) + " - Rabbit (1).jpg"));
        Assert.Null(State.ParseShotName("261128_161505_001.jpg"));  // a camera photo
    }

    [Theory]
    [InlineData(60, 40, true)]    // central Europe in winter, the picture 40 seconds after the kill
    [InlineData(-300, 0, true)]   // the east coast of North America
    [InlineData(330, 40, true)]   // India
    [InlineData(345, 40, true)]   // Nepal
    [InlineData(0, 600, true)]    // the last minute after the kill
    [InlineData(60, 780, false)]  // more than ten minutes later
    [InlineData(60, -90, true)]   // the kill's own time comes a little after the picture's
    [InlineData(60, -300, false)] // far before it
    [InlineData(75, 40, false)]   // no zone is a quarter of an hour off a whole one (but the three-quarter-hour ones)
    public void TestTheTimeOfAFileFitsAKillUnderAnyRealTimeZoneAndOnlyInTheMinutesAroundIt(int zoneMinutes, int after, bool fits)
    {
        var local = Rabbit.AddMinutes(zoneMinutes).AddSeconds(after);
        local = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0);  // a name has no seconds
        Assert.Equal(fits, State.ShotDelay(local, new DateTimeOffset(Rabbit).ToUnixTimeSeconds()) is not null);
    }

    [Theory]
    [InlineData(1600, 900)]
    [InlineData(1920, 1071)]
    [InlineData(1920, 1080)]
    [InlineData(1024, 768)]
    [InlineData(640, 480)]
    [InlineData(2560, 1440)]
    public void TestAPictureWithWhatTheGamesEncoderWritesAtAGameWindowSizeIsTheGames(int width, int height) =>
        Assert.Null(ShotJpeg.Refuse(Jpeg(width, height)));

    public static TheoryData<string, byte[]> Forged => new()
    {
        { "Exif first, as a camera or a phone writes it", Jpeg(before: Seg(0xE1, [.. "Exif"u8.ToArray(), 0, 0, 1, 2, 3])) },
        { "a comment after the JFIF header", Jpeg(after: Seg(0xFE, "hidden note"u8.ToArray())) },
        { "an Exif segment after the JFIF header", Jpeg(after: Seg(0xE1, [.. "Exif"u8.ToArray(), 0, 0])) },
        { "a restart interval", Jpeg(after: Seg(0xDD, 0, 4)) },
        { "a JFIF 1.2 header", Jpeg(jfif: [.. "JFIF"u8.ToArray(), 0, 1, 2, 1, 0, 72, 0, 72, 0, 0]) },
        { "a JFIF header with no density, as a paint program or a browser writes it", Jpeg(jfif: [.. "JFIF"u8.ToArray(), 0, 1, 1, 0, 0, 1, 0, 1, 0, 0]) },
        { "a JFIF header with a thumbnail", Jpeg(jfif: [.. "JFIF"u8.ToArray(), 0, 1, 1, 1, 0, 72, 0, 72, 1, 1, 1, 2, 3]) },
        { "another quality: the luma table", Jpeg(luma: [.. ShotJpeg.Luma[..1], 2, .. ShotJpeg.Luma[2..]]) },
        { "another quality: the chroma table", Jpeg(chroma: [.. ShotJpeg.Chroma[..5], 99, .. ShotJpeg.Chroma[6..]]) },
        { "samples 4:4:4", Jpeg(components: [3, 1, 0x11, 0, 2, 0x11, 1, 3, 0x11, 1]) },
        { "samples 4:2:2", Jpeg(components: [3, 1, 0x21, 0, 2, 0x11, 1, 3, 0x11, 1]) },
        { "one component", Jpeg(components: [1, 1, 0x11, 0]) },
        { "tables in other slots", Jpeg(components: [3, 1, 0x22, 0, 2, 0x11, 0, 3, 0x11, 0]) },
        { "a progressive frame", Jpeg(frame: 0xC2) },
        { "an extended sequential frame", Jpeg(frame: 0xC1) },
        { "Huffman tables in another order", Jpeg(huffmanIds: [0x00, 0x01, 0x10, 0x11]) },
        { "bytes after the end marker", Jpeg(trailing: "PAYLOAD"u8.ToArray()) },
        { "a thumbnail's size", Jpeg(242, 242) },
        { "too small a window", Jpeg(320, 180) },
        { "too wide a window", Jpeg(7681, 1080) },
        { "a banner", Jpeg(1920, 384) },
        { "a portrait", Jpeg(900, 1600) },
        { "a PNG", [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13] },
        { "a web page", Encoding.ASCII.GetBytes("<html><script>alert(1)</script></html>") },
        { "an empty file", [] },
        { "no end marker", Jpeg()[..^2] },
        { "cut in a segment", Jpeg()[..40] },
        { "a marker inside the scan", Jpeg().Select((x, i) => i == Jpeg().Length - 7 ? (byte)0xFF : x).ToArray() },
    };

    [Theory]
    [MemberData(nameof(Forged))]
    public void TestAPictureThatIsNotTheGamesIsRefused(string why, byte[] picture)
    {
        Assert.NotNull(ShotJpeg.Refuse(picture));
        Kill(A, 1, 17, Rabbit);
        Assert.Equal((400, "invalid"), Send(A, Name(Rabbit, "Test Rabbit"), picture));
        Assert.Empty(Stored(A));
        Assert.Empty(state.ListShots(null));
        _ = why;
    }

    [Fact]
    public void TestTheQuantizationTablesAreOneIdAndSixtyFourValuesEach()
    {
        Assert.Equal((65, 0, 65, 1), (ShotJpeg.Luma.Length, ShotJpeg.Luma[0], ShotJpeg.Chroma.Length, ShotJpeg.Chroma[0]));
        Assert.Equal([0, 8, 6, 6, 7, 6, 5, 8, 7, 7, 7, 9, 9, 8, 10, 12], ShotJpeg.Luma[..16]);  // the encoder's quality 75
        Assert.Equal([1, 9, 9, 9, 12, 11, 12, 24, 13, 13, 24, 50, 33, 28, 33, 50], ShotJpeg.Chroma[..16]);
    }

    [Fact]
    public void TestTheHuffmanTablesLengthsMustAddUp()
    {
        var picture = Jpeg();
        var at = Array.IndexOf(picture, (byte)0xC4) + 4;  // the first table's first count
        picture[at] += 1;
        Assert.NotNull(ShotJpeg.Refuse(picture));
    }

    [Fact]
    public void TestAFileBecomesThePictureOfTheKillItNamesAndOnlyOfThatKillAndOnlyOnce()
    {
        Kill(A, 1, 17, Rabbit);
        Kill(A, 2, 0, Dog);
        var data = Jpeg(fill: 7);
        Assert.Equal((200, "attached"), Send(A, Name(Rabbit, "Test Rabbit"), data));
        var file = Assert.Single(Stored(A));
        Assert.Equal(data, File.ReadAllBytes(file));  // every byte of it is the game's: stored as it is
        var row = Assert.Single(Gallery(A))!;
        Assert.Equal(("Test Rabbit", 1L), ((string?)row["animal"], (long?)row["kill"]));
        Assert.StartsWith($"https://web.test/photos/{A}/display-", (string)row["url"]!);
        // the same picture again, another picture of the same kill: nothing is stored
        Assert.Equal((200, "already"), Send(A, Name(Rabbit, "Test Rabbit"), data));
        Assert.Equal((200, "has_picture"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 8)));
        Assert.Single(Stored(A));
        // the dog kill is another file's: the name's species and time decide
        Assert.Equal((200, "attached"), Send(A, Name(Dog, "Test Dog", zoneMinutes: -300), Jpeg(fill: 9)));
        Assert.Equal(2, Stored(A).Length);
        Assert.Equal(2, Gallery(A).Count);
        Assert.Empty(state.ListShots(null));
    }

    [Fact]
    public void TestAFileThatFitsNoKillOfThePlayerIsKeptForTheOperatorAndNeverShown()
    {
        Kill(A, 1, 17, Rabbit);
        Kill(B, 1, 17, Rabbit);  // another player's kill of the same animal and time is not the player's
        Assert.Equal("200 review, 200 review, 200 review, 200 review", Kinds(
            Send(A, Name(Rabbit, "Test Dog"), Jpeg(fill: 1)),                          // another animal
            Send(A, Name(Rabbit, "Test Rabbit", reserve: "Elsewhere"), Jpeg(fill: 2)),  // another reserve
            Send(A, Name(Rabbit.AddMinutes(30), "Test Rabbit"), Jpeg(fill: 3)),        // half an hour later: no zone makes it the kill's
            Send(A, Name(Rabbit.AddDays(1), "Test Rabbit"), Jpeg(fill: 4))));          // another day
        Assert.Empty(Stored(A));
        Assert.Empty(Gallery(A));
        var kept = state.ListShots(null);
        Assert.Equal(4, kept.Count);
        Assert.All(kept, r => Assert.Equal((A, "review"), (r.Account, r.State)));
        Assert.Equal(4, Directory.GetFiles(Path.Combine(tmp, "shots")).Length);
        Assert.Equal((200, "attached"), Send(B, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 5)));  // the same name is the picture of B's own kill
        Assert.Single(Stored(B));
    }

    [Fact]
    public void TestTwoKillsEquallyNearReviewTheFileAndTheNearerOneTakesIt()
    {
        Kill(A, 1, 17, Rabbit);
        Kill(A, 2, 17, Rabbit.AddSeconds(-60));
        Kill(A, 3, 17, Rabbit.AddMinutes(30));  // too far: not a candidate
        Assert.Equal((200, "attached"), Send(A, Name(Rabbit, "Test Rabbit", after: 40), Jpeg(fill: 1)));  // kill 1 is 40 s before, kill 2 100 s
        Assert.Equal(1L, (long?)Assert.Single(Gallery(A))!["kill"]);
        Assert.Equal((200, "attached"), Send(A, Name(Rabbit, "Test Rabbit", after: 40), Jpeg(fill: 2)));  // kill 1 has one now: kill 2 is the only free one
        Assert.Equal(2, Gallery(A).Count);
        Assert.Equal((200, "has_picture"), Send(A, Name(Rabbit, "Test Rabbit", after: 40), Jpeg(fill: 3)));  // both have one
        var t = new DateTime(2026, 11, 29, 20, 10, 0, DateTimeKind.Utc);
        Kill(A, 4, 0, t);
        Kill(A, 5, 0, t.AddMinutes(2));  // the file's minute is one minute after the first and one before the second
        Assert.Equal((200, "review"), Send(A, Name(t.AddMinutes(1), "Test Dog", zoneMinutes: 0, after: 0), Jpeg(fill: 4)));
        Assert.Single(state.ListShots(null));
    }

    [Fact]
    public void TestAKillOfARestoredHuntGetsThePictureAndKeepsItsLinkInTheSavedHunt()
    {
        Saved(A, 777, "Test Rabbit", Rabbit);
        Assert.Equal((200, "attached"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg()));
        var kill = Assert.Single(JsonNode.Parse(state.ExpeditionReply(A, "{}"u8.ToArray()))!["kills"]!.AsArray())!;
        Assert.Contains($"/photos/{A}/", (string)kill["kill"]!["photo"]!);  // the saved link of the official host is replaced by the stored picture
        var row = Assert.Single(Gallery(A))!;
        Assert.Equal(("Test Rabbit", "120.5"), ((string?)row["animal"], (string?)row["label"]));
        Assert.Equal((200, "has_picture"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 5)));
        // a restored kill whose backup brought its own kill photo has a picture already
        Saved(A, 778, "Test Dog", Dog, photo: "https://photos.example/k/778.jpg");
        Directory.CreateDirectory(Path.Combine(tmp, "photos", A.ToString()));
        File.WriteAllBytes(Path.Combine(tmp, "photos", A.ToString(), "kills_photos.example_k_778.jpg"), Jpeg());
        Assert.Equal((200, "has_picture"), Send(A, Name(Dog, "Test Dog"), Jpeg(fill: 6)));
    }

    [Fact]
    public void TestAnAccountWithNoKillDataKeepsEveryFileForTheOperator()
    {
        Assert.Equal((200, "review"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg()));
        Assert.Empty(Gallery(A));
        Assert.Equal((200, "already"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg()));
    }

    [Fact]
    public void TestAFileTheNameOrThePictureRefusesIsNotKept()
    {
        Kill(A, 1, 17, Rabbit);
        Assert.Equal("400 invalid, 400 invalid, 400 invalid, 400 invalid", Kinds(
            Send(A, "holiday.jpg", Jpeg()),
            Send(A, Name(Rabbit, "Test Rabbit"), Encoding.ASCII.GetBytes("<html>")),
            Send(A, Name(Rabbit, "Test Rabbit"), Jpeg(width: 100)),
            Send(A, Name(Rabbit, "Test Rabbit"), Jpeg(frame: 0xC2))));
        Assert.Equal((413, "too_large"), Send(A, Name(Rabbit, "Test Rabbit"), new byte[State.ShotMaxBytes + 1]));
        Assert.Empty(Stored(A));
        Assert.Empty(state.ListShots(null));
    }

    [Fact]
    public void TestAnAccountSendsAtMostThreeHundredFilesADayAndKeepsAtMostThirtyForTheOperator()
    {
        for (var i = 0; i < State.ShotsPerDay; i++)
            Assert.Equal(400, state.AddLocalShot(A, "x.jpg", []).Status);
        Assert.Equal((429, "limit"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg()));
        Assert.Equal((200, "review"), Send(B, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 200)));  // another account's day is its own
        for (var i = 1; i < State.ShotReviewMax; i++)
            Assert.Equal((200, "review"), Send(B, Name(Rabbit, "Test Rabbit"), Jpeg(fill: (byte)(200 + i))));
        Assert.Equal((429, "full"), Send(B, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 1)));
    }

    [Fact]
    public void TestTheOperatorAttachesADeletesAKeptFileAndAPublishedOneAndTheSameBytesAreRefusedAfterwards()
    {
        var at = Rabbit.AddHours(5).AddMinutes(20);  // 20 minutes off the kill under every zone: Rabbit's name is no name of it
        Kill(A, 9, 17, at);
        var wrong = Name(Rabbit, "Test Rabbit");
        Assert.Equal((200, "review"), Send(A, wrong, Jpeg(fill: 1)));
        Assert.Equal((200, "review"), Send(A, wrong, Jpeg(fill: 2)));
        var kept = state.ListShots(null);
        Assert.Equal(2, kept.Count);
        Assert.StartsWith("account " + A + " has no kill 5", state.AttachShot(kept[0].Id, 5)!);
        Assert.Null(state.AttachShot(kept[0].Id, 9));  // whatever the name says
        Assert.Contains("has a picture already", state.AttachShot(kept[1].Id, 9));
        Assert.Single(Gallery(A));
        Assert.Single(state.ListShots(null));  // the first is attached now
        Assert.Equal(2, state.ListShots(A).Count);
        Assert.True(File.Exists(state.ShotPath(kept[1].Id)));
        Assert.True(state.RemoveShot(kept[1].Id));
        Assert.Null(state.ShotPath(kept[1].Id));
        Assert.Equal((400, "invalid"), Send(A, wrong, Jpeg(fill: 2)));  // removed: not again
        Assert.True(state.RemoveShot(kept[0].Id));  // the attached one goes from the gallery too
        Assert.Empty(Gallery(A));
        Assert.Empty(Stored(A));
        Assert.False(state.RemoveShot(kept[0].Id));
        Assert.Empty(Directory.GetFiles(Path.Combine(tmp, "shots")));
        // a player who deleted the picture of a kill sends it again: the kill has none
        Assert.Equal((400, "invalid"), Send(A, wrong, Jpeg(fill: 1)));  // that one the operator removed
        Assert.Equal((200, "attached"), Send(A, Name(at, "Test Rabbit"), Jpeg(fill: 3)));
        var photo = (long)Assert.Single(Gallery(A))!["id"]!;
        Assert.True(state.DeletePhoto(A, photo));
        Assert.Equal((200, "attached"), Send(A, Name(at, "Test Rabbit"), Jpeg(fill: 3)));
    }

    [Fact]
    public void TestTheKeptFilesGoWithTheAccount()
    {
        Assert.Equal((200, "review"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 1)));
        Assert.Equal((200, "review"), Send(B, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 1)));  // the same picture: one file
        Assert.Single(Directory.GetFiles(Path.Combine(tmp, "shots")));
        new Uploads(state, tmp).Delete(A);
        Assert.Single(Directory.GetFiles(Path.Combine(tmp, "shots")));  // B still has it
        Assert.Single(state.ListShots(null));
        new Uploads(state, tmp).Delete(B);
        Assert.Empty(Directory.GetFiles(Path.Combine(tmp, "shots")));
    }

    async Task<(Reply Reply, JsonNode Body)> Post(string name, byte[] body, string? session = null, bool own = true)
    {
        (string, string)[] headers = [("Content-Type", "image/jpeg"), .. own ? [("X-Requested-With", "XMLHttpRequest")] : Array.Empty<(string, string)>(), ("Cookie", "hr_session=" + (session ?? cookie))];
        var reply = await server.SendAsync("POST", "web.test", "/account/shots?name=" + Uri.EscapeDataString(name), headers, body);
        return (reply, JsonNode.Parse(reply.Body)!);
    }

    [Fact]
    public async Task TestTheRouteTakesOneFileAFileForTheSignedInPlayerFromOurOwnPagesOnly()
    {
        Kill(A, 1, 17, Rabbit);
        var name = Name(Rabbit, "Test Rabbit");
        var (reply, body) = await Post(name, Jpeg());
        Assert.Equal((200, "attached"), (reply.Status, (string?)body["status"]));
        var again = await Post(name, Jpeg());
        Assert.Equal((200, "already"), (again.Reply.Status, (string?)again.Body["status"]));
        Assert.Equal(400, (await Post(name, Jpeg(fill: 5), own: false)).Reply.Status);  // not from a page of ours
        Assert.Equal(401, (await Post(name, Jpeg(fill: 5), session: "nope")).Reply.Status);
        Assert.Equal(413, (await Post(name, new byte[State.ShotMaxBytes + 1])).Reply.Status);
        Assert.Equal("invalid", (string?)(await Post("holiday.jpg", Jpeg(fill: 5))).Body["status"]);
        Assert.Single(Stored(A));
    }

    [Fact]
    public void TestAPhotoIdTheNewestDeletedPhotoLeavesIsReusedAndAShotsRecordStillNamesItsOwnPicture()
    {
        Kill(A, 1, 17, Rabbit);
        Kill(A, 2, 0, Dog);
        var first = Jpeg(fill: 1);
        Assert.Equal((200, "attached"), Send(A, Name(Rabbit, "Test Rabbit"), first));
        var rowOfFirst = state.ListShots(A).Single().Id;
        var photo = (long)Assert.Single(Gallery(A))!["id"]!;
        Assert.True(state.DeletePhoto(A, photo));  // the newest photo: its id is the next one's
        Assert.Equal((200, "attached"), Send(A, Name(Dog, "Test Dog", zoneMinutes: -300), Jpeg(fill: 2)));
        Assert.Equal(photo, (long)Assert.Single(Gallery(A))!["id"]!);  // the other kill's picture took the id

        Assert.True(state.RemoveShot(rowOfFirst));  // the stale record: it deletes nothing of the picture that has its id now
        Assert.Single(Gallery(A));
        Assert.Single(Stored(A));
        Assert.Equal((200, "has_picture"), Send(A, Name(Dog.AddMinutes(1), "Test Dog", zoneMinutes: -300), Jpeg(fill: 3)));  // the dog kill has its picture
    }

    [Fact]
    public void TestAResentShotWhoseIdWasReusedIsNotAlreadyAndTakesItsKillAgain()
    {
        Kill(A, 1, 17, Rabbit);
        Kill(A, 2, 0, Dog);
        var first = Jpeg(fill: 1);
        Assert.Equal((200, "attached"), Send(A, Name(Rabbit, "Test Rabbit"), first));
        Assert.True(state.DeletePhoto(A, (long)Assert.Single(Gallery(A))!["id"]!));
        Assert.Equal((200, "attached"), Send(A, Name(Dog, "Test Dog", zoneMinutes: -300), Jpeg(fill: 2)));  // takes the id the first one had
        Assert.Equal((200, "attached"), Send(A, Name(Rabbit, "Test Rabbit"), first));  // not "already": the id now holds another picture
        Assert.Equal(2, Gallery(A).Count);
        Assert.Equal(2, Stored(A).Length);
    }

    [Fact]
    public void TestAShotKeptForReviewTakesItsKillOnceTheKillIsThere()
    {
        Assert.Equal((200, "review"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 1)));
        Assert.Equal((200, "review"), Send(A, Name(Dog, "Test Dog"), Jpeg(fill: 2)));  // fits nothing yet and nothing later
        Assert.Equal(2, state.ListShots(null).Count);
        state.RematchShots(A);
        Assert.Equal(2, state.ListShots(null).Count);  // nothing changed: nothing is attached
        Kill(A, 1, 17, Rabbit);
        state.RematchShots(A);
        var row = Assert.Single(Gallery(A))!;
        Assert.Equal("Test Rabbit", (string?)row["animal"]);
        var kept = Assert.Single(state.ListShots(null));  // the dog's file stays
        Assert.Equal(Name(Dog, "Test Dog"), kept.Name);
        Assert.Single(Directory.GetFiles(Path.Combine(tmp, "shots")));  // the matched one's kept file is gone
        Assert.Equal((200, "already"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 1)));
    }

    [Fact]
    public void TestARestoreBringsTheKillsAndTheShotsKeptBeforeItFindThem()
    {
        state.CreateAccount(1001, "restored");
        var killAt = DateTimeOffset.FromUnixTimeSeconds(1700000600).UtcDateTime;  // kill 778 of TestZip.Pictures: no picture in its zip
        Assert.Equal((200, "review"), Send(1001, Name(killAt, "Test Deer"), Jpeg(fill: 4)));
        Restorer.Import(state, TestZip.Own().Pictures().Write(tmp, "backup.zip"), null, tmp);
        Assert.Empty(state.ListShots(null));
        Assert.Contains(state.PublicGallery(1001, 1, "https://web.test", 1001)["rows"]!.AsArray(), r => (string?)r!["label"] == "80");  // the shot is kill 778's picture (score 80; the gallery's other rows are 777's)
        Assert.Contains(Directory.GetFiles(Path.Combine(tmp, "photos", "1001")), f => Path.GetFileName(f).Contains("-2-"));
    }

    [Fact]
    public void TestDeletingWhenNoShotsFolderWasEverMadeDoesNotThrowAndAnAccountGoneAnswersInvalid()
    {
        Kill(A, 1, 17, Rabbit);
        Assert.Equal((200, "attached"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg()));
        Assert.False(Directory.Exists(Path.Combine(tmp, "shots")));
        Assert.True(state.RemoveShot(state.ListShots(A).Single().Id));
        Assert.False(Directory.Exists(Path.Combine(tmp, "shots")));
        Assert.Equal((200, "review"), Send(B, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 6)));
        Directory.Delete(Path.Combine(tmp, "shots"), true);  // the folder is gone (a restore of the volume, a clean-up)
        Assert.True(state.RemoveShot(state.ListShots(B).Single().Id));
        new Uploads(state, tmp).Delete(B);  // and an account delete finds nothing to delete either
    }

    [Fact]
    public async Task TestTheRouteAsksTheDaysLimitBeforeItReadsTheBodyAndTakesTwoFilesAtOnce()
    {
        for (var i = 0; i < State.ShotsPerDay; i++) Assert.Equal(400, state.AddLocalShot(A, "x.jpg", []).Status);
        var (limited, body) = await Post("anything.jpg", Jpeg());
        Assert.Equal((429, "limit"), (limited.Status, (string?)body["status"]));
        Assert.True(state.EnterShot(B));
        Assert.True(state.EnterShot(B));
        Assert.False(state.EnterShot(B));  // a third at once
        state.LeaveShot(B);
        Assert.True(state.EnterShot(B));
        state.LeaveShot(B);
        state.LeaveShot(B);
        Assert.True(state.EnterShot(B));
    }

    [Fact]
    public void TestAFileNameKeepsNoFormatCharacterThatCouldReorderOrHideWhatTheOperatorReads()
    {
        var name = Name(Rabbit, "Test Rabbit").Replace("Test", "\u202ETest\u200B");  // a right-to-left override and a zero-width space
        Assert.Equal((200, "review"), Send(A, name, Jpeg(fill: 1)));
        Assert.Equal(Name(Rabbit, "Test Rabbit"), state.ListShots(null).Single().Name);
        Kill(A, 1, 17, Rabbit);
        Assert.Equal((200, "attached"), Send(A, name, Jpeg(fill: 2)));  // the marks did not change what the name says
    }

    [Fact]
    public void TestAFileThatCannotBeReadAfterARestoreStaysKeptAndTheRematchDoesNotThrow()
    {
        Assert.Equal((200, "review"), Send(A, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 1)));
        Kill(A, 1, 17, Rabbit);
        var kept = Directory.GetFiles(Path.Combine(tmp, "shots")).Single();
        using (new FileStream(kept, FileMode.Open, FileAccess.Read, FileShare.None))  // held by another program: reading it fails
            state.RematchShots(A);
        Assert.Single(state.ListShots(null));
        Assert.Empty(Gallery(A));
        state.RematchShots(A);  // the next restore finds it readable
        Assert.Empty(state.ListShots(null));
        Assert.Single(Gallery(A));
    }

    [Fact]
    public void TestAnAccountDeletedBeforeItsFileIsKeptAnswersInvalidAndStoresNothing()
    {
        new Uploads(state, tmp).Delete(B);
        Assert.Equal((404, "invalid"), Send(B, Name(Rabbit, "Test Rabbit"), Jpeg(fill: 7)));
        Assert.Empty(state.ListShots(null));
        Assert.False(Directory.Exists(Path.Combine(tmp, "shots")) && Directory.GetFiles(Path.Combine(tmp, "shots")).Length > 0);
    }
}
