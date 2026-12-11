using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>A gallery photo's link (its opaque display name) opens for anyone who has it, signed out too (#1573). The players and pictures are invented.</summary>
public class GalleryPublicLinkTests : StateTestBase, IAsyncLifetime
{
    const long Owner = 8;
    static readonly JsonObject Cfg = new(Replay.HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));
    static readonly byte[] Jpeg = [255, 216, 255, 224, 1, 2, 3];
    Loopback server = null!;

    public async ValueTask InitializeAsync()
    {
        state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false);
        state.CreateAccount(Owner, "second");
        server = await Loopback.StartAsync(new Replay.Game(Cfg, state, tmp), tmp);
    }

    protected override async ValueTask StopServersAsync() => await server.DisposeAsync();

    long Photo(int type = 2)
    {
        using var con = state.Store.Open(Owner);
        var id = con.Insert("INSERT INTO photos (account_id, hash, photo_type, ts) VALUES ($a, 1, ?, 1)", type);
        var file = state.PhotoName(Owner, id, type.ToString());
        con.Exec("UPDATE photos SET file = ? WHERE account_id = $a AND id = ?", file, id);
        var dir = Path.Combine(tmp, "photos", Owner.ToString());
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, file), Jpeg);
        return id;
    }

    Task<Reply> Get(string path, params (string, string)[] headers) => server.SendAsync("GET", "web.test", path, headers);

    /// <summary>The bare link of the photo, as the owner's gallery gives it (path only).</summary>
    async Task<string> Link(long photo)
    {
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={state.Store.CreateWebSession(Owner, TimeSpan.FromHours(1))}");
        var rows = JsonNode.Parse((await Get("/hunters/second/gallery", cookie)).Body)!["rows"]!.AsArray();
        return new Uri((string)rows.Single(r => (long)r!["id"]! == photo)!["share"]!).AbsolutePath;
    }

    [Fact]
    public async Task APhotoLinkOpensSignedOutAsACachedImageButItsStoredFileDoesNot()
    {
        var photo = Photo();
        var link = await Link(photo);
        Assert.Matches(@"\A/photos/8/display-[0-9a-f]{32}\.jpg\z", link);
        var reply = await Get(link);
        Assert.Equal(200, reply.Status);
        Assert.Equal(Jpeg, reply.Body);
        Assert.Contains(("Content-Type", "image/jpeg"), reply.Headers);
        Assert.Contains(("Cache-Control", "public, max-age=14400"), reply.Headers);
        using var con = state.Store.Open(Owner);
        var stored = (string)con.Scalar("SELECT file FROM photos WHERE account_id = $a AND id = ?", photo)!;
        Assert.Equal(401, (await Get("/photos/8/" + stored)).Status);  // only the opaque name is public
    }

    [Fact]
    public async Task AWrongNameDeletedPhotoOrBannedOwnerIs404()
    {
        var (gone, kept) = (Photo(), Photo());
        var (goneLink, keptLink) = (await Link(gone), await Link(kept));
        Assert.Equal(404, (await Get("/photos/8/display-" + new string('0', 32) + ".jpg")).Status);  // a valid-looking name nobody was given
        Assert.Equal(404, (await Get("/photos/8/display-zz.jpg")).Status);  // not hex
        Assert.Equal(404, (await Get(keptLink.Replace("/photos/8/", "/photos/7/"))).Status);  // another account's folder
        Assert.True(state.DeletePhoto(Owner, gone));
        Assert.Equal(404, (await Get(goneLink)).Status);
        Assert.Equal(200, (await Get(keptLink)).Status);
        using (var con = state.Store.Open())
            con.Exec("UPDATE accounts SET banned = 1 WHERE id = ?", Owner);
        Assert.Equal(404, (await Get(keptLink)).Status);
    }

    [Fact]
    public async Task AnAutomaticScreenshotIsNotServedEvenUnderTheNameAGalleryPictureWouldHave()
    {
        var shot = Photo(type: 14);
        using var con = state.Store.Open(Owner);
        var stored = (string)con.Scalar("SELECT file FROM photos WHERE account_id = $a AND id = ?", shot)!;
        var name = "display-" + Convert.ToHexStringLower(HMACSHA256.HashData(state.Store.JwtKey, Encoding.UTF8.GetBytes($"photo-display:{Owner}/{stored}")))[..32] + ".jpg";
        Assert.Equal(404, (await Get($"/photos/8/{name}")).Status);  // no gallery row links it, so its display link opens nothing
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={state.Store.CreateWebSession(Owner, TimeSpan.FromHours(1))}");
        Assert.Empty(JsonNode.Parse((await Get("/hunters/second/gallery", cookie)).Body)!["rows"]!.AsArray());
        Assert.Equal(401, (await Get("/photos/8/" + stored)).Status);  // the stored name still needs a session
    }

    [Fact]
    public async Task ADeletedAccountsPhotoLinkIs404()
    {
        var link = await Link(Photo());
        Assert.Equal(200, (await Get(link)).Status);
        state.Store.DeleteAccount(Owner);
        Assert.Equal(404, (await Get(link)).Status);
    }

    [Fact]
    public async Task APhotoLinkWithAQueryGoesToTheBareLinkAndNeverToTheFile()
    {
        var link = await Link(Photo());
        Assert.DoesNotContain("?", link);
        foreach (var query in new[] { "?viewer=1&until=1&key=old", "?n=2" })
        {
            var moved = await Get(link + query);
            Assert.Equal(301, moved.Status);
            Assert.Equal(link, moved.Headers.Single(h => h.Name == "Location").Value);
            Assert.Empty(moved.Body);
        }
    }
}
