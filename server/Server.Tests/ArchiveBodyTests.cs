using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The body of an archive restore (#1115): male unless the archive's listed avatar says otherwise, an own backup's zip keeps its gender, and `admin body-fix` gives the earlier archive restores the male body once.
/// Invented list: 1000000 and 1000002 are male, 1000009 and 1000011 female (the default female head is 1000009).</summary>
public class ArchiveBodyTests : StateTestBase
{
    string ArchivePath => Path.Combine(tmp, "archive.db");
    int accounts;

    public ArchiveBodyTests()
    {
        state = new State(Db, Py.DumpBytes(Fixtures.CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false,
            avatars: (JsonArray)JsonNode.Parse("""[{"id": 1000000, "url": "https://avatar.test/256/1000000.png", "gender": "m"}, {"id": 1000002, "url": "https://avatar.test/256/1000002.png", "gender": "m"}, {"id": 1000009, "url": "https://avatar.test/256/1000009.png", "gender": "f"}, {"id": 1000011, "url": "https://avatar.test/256/1000011.png", "gender": "f"}, {"id": 1002009, "url": "https://avatar.test/256/1002009.png", "gender": "f"}]""")!);
        MakeArchive();
    }

    const string Own = "https://avatars.example/uploads/thumb/242x242/{0}.jpg";

    /// <summary>Six archived players, none with a gender: 3001, 3004, 3005 and 3006 have their own uploaded picture, 3002 the listed female avatar 1002009, 3003 the listed male 1000002.</summary>
    void MakeArchive()
    {
        using var con = new SqliteConnection($"Data Source={ArchivePath};Pooling=False");
        con.Open();
        void Run(string sql, params (string, object)[] ps)
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (k, v) in ps) cmd.Parameters.AddWithValue(k, v);
            cmd.ExecuteNonQuery();
        }
        Run("CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT); INSERT INTO meta VALUES ('format', '1');"
            + "CREATE TABLE player(uid INTEGER PRIMARY KEY, handle TEXT NOT NULL, hostname TEXT NOT NULL, hunterscore INTEGER NOT NULL);"
            + "CREATE UNIQUE INDEX player_hostname ON player(hostname);"
            + "CREATE TABLE reply(uid INTEGER NOT NULL, path TEXT NOT NULL, endpoint TEXT NOT NULL, params TEXT NOT NULL, status INTEGER NOT NULL, body BLOB NOT NULL, PRIMARY KEY(uid, path));");
        void Player(long uid, string handle, string avatar)
        {
            Run("INSERT INTO player VALUES ($u, $h, $k, 100)", ("$u", uid), ("$h", handle), ("$k", handle.ToLowerInvariant()));
            Run("INSERT INTO reply VALUES ($u, $p, '/v1/Public_user/getByHostname', $q, 200, $b)", ("$u", uid), ("$p", $"Public_user_getByHostname__hostname={handle}.json"),
                ("$q", new JsonObject { ["hostname"] = handle }.ToJsonString()),
                ("$b", Encoding.UTF8.GetBytes($$"""{"id":{{uid}},"handle":"{{handle}}","hostname":"{{handle.ToLowerInvariant()}}","hunterscore":100,"avatar":"{{avatar}}"}""")));
            Run("INSERT INTO reply VALUES ($u, $p, '/v1/Inventory/dict', $q, 200, $b)", ("$u", uid), ("$p", $"Inventory_dict__user_id={uid}.json"),
                ("$q", new JsonObject { ["user_id"] = uid.ToString() }.ToJsonString()), ("$b", "{}"u8.ToArray()));
        }
        Player(3001, "Ownpic", string.Format(Own, 3001));
        Player(3002, "Femlist", "https://avatar.test/256/1002009.png");
        Player(3003, "Malelist", "https://avatar.test/256/1000002.png");
        Player(3004, "Chosen", string.Format(Own, 3004));
        Player(3005, "Nogender", string.Format(Own, 3005));
        Player(3006, "Zipped", string.Format(Own, 3006));
    }

    long Claim(string name)
    {
        var id = state.Store.NextServerId();
        state.CreateAccount(id, "p" + accounts, "7656119000000100" + accounts++);
        Assert.Equal("restored", new Claims(state, new Archive(ArchivePath), tmp) { Alert = _ => { } }.Claim(id, name, false, false).Kind);
        return id;
    }

    /// <summary>The account's gender (-1: none) and face.</summary>
    (long Gender, long Face) Body(long account) => (state.Store.AccountJson(account)["gender"] is { } g ? (long)g : -1, (long)state.Store.AccountJson(account)["face"]!);

    long ProfileGender(long account)
    {
        using var con = state.Store.Open(account);
        return con.Scalar("SELECT json_extract(body, '$.gender') FROM profile WHERE account_id = $a") as long? ?? -1;
    }

    /// <summary>The state an archive restore left before this rule: the female body, written the way a restore does.</summary>
    void OldRestore(long account, long? gender, long face)
    {
        using var con = state.Store.Open();
        con.Exec("UPDATE accounts SET account = json_set(account, '$.face', ?, '$.avatar_id', ?) WHERE id = ?", face, face, account);
        con.Exec(gender is null ? "UPDATE accounts SET account = json_remove(account, '$.gender') WHERE id = ?" : $"UPDATE accounts SET account = json_set(account, '$.gender', {gender}) WHERE id = ?", account);
        using var mine = state.Store.Open(account);
        mine.Exec("UPDATE profile SET body = json_set(body, '$.gender', ?) WHERE account_id = $a", gender ?? 0);
    }

    [Fact]
    public void AnArchiveRestoreIsMaleWhetherItHasItsOwnPictureOrAListedAvatarOfThatGender()
    {
        var own = Claim("Ownpic");
        Assert.Equal((1L, 1000000L), Body(own));  // no gender in the archive and no listed avatar: the male body and its default head
        Assert.Equal(1L, ProfileGender(own));
        Assert.Equal((1L, 1000002L), Body(Claim("Malelist")));
    }

    [Fact]
    public void AnArchiveProfileWithAListedFemaleAvatarTakesHerGender()
    {
        var woman = Claim("Femlist");
        Assert.Equal((0L, 1000009L), Body(woman));
        Assert.Equal(0L, ProfileGender(woman));
    }

    [Fact]
    public void AZipRestoreKeepsTheGenderOfTheZip()
    {
        var dir = Directory.CreateDirectory(Path.Combine(tmp, "zips")).FullName;
        Restorer.Import(state, TestZip.Own(uid: "1001", handle: "woman", gender: 0).Write(dir, "f.zip"), null, tmp);
        Restorer.Import(state, TestZip.Own(uid: "1002", handle: "man", steam: "76561190000000002", gender: 1).Write(dir, "m.zip"), null, tmp);
        Assert.Equal((0L, 1000009L), Body(1001));  // the zip's gender is the real one: no male default over it
        Assert.Equal((1L, 1000000L), Body(1002));
    }

    [Fact]
    public void APublicZipRestoreIsMaleLikeAnArchiveRestore()
    {
        var dir = Directory.CreateDirectory(Path.Combine(tmp, "zips")).FullName;
        Restorer.Import(state, TestZip.Public("1003").Write(dir, "p.zip"), null, tmp);  // the public pages hold no gender
        Assert.Equal((1L, 1000000L), Body(1003));
        Assert.Equal(1L, ProfileGender(1003));
    }

    [Fact]
    public void TheBodyFixChangesOnlyTheArchiveRestoresWithTheFemaleBodyAndASecondRunChangesNothing()
    {
        var target = Claim("Ownpic");  // restored before the rule: the female body, the restore's head
        OldRestore(target, 0, 1000009);
        var none = Claim("Nogender");  // an even older restore: no gender at all
        OldRestore(none, null, 1000009);
        var listed = Claim("Femlist");  // the archive's own listed female avatar: stays
        var chosen = Claim("Chosen");   // a listed avatar chosen and then the own picture again: another female head stays
        OldRestore(chosen, 0, 1000011);
        var male = Claim("Malelist");   // already male
        var dir = Directory.CreateDirectory(Path.Combine(tmp, "zips")).FullName;
        Restorer.Import(state, TestZip.Own(uid: "1001", handle: "woman", gender: 0).Write(dir, "f.zip"), null, tmp);
        Assert.Equal("restored", new Claims(state, new Archive(ArchivePath), tmp) { Alert = _ => { } }.Claim(1001, "Zipped", false, true).Kind);  // a claim over a zip: the zip's gender stays
        state.CreateAccount(70, "plain");  // no claim at all
        OldRestore(70, 0, 1000009);
        var ids = new[] { target, none, listed, chosen, male, 1001, 70 };
        var before = ids.Select(Body).ToArray();
        Assert.Equal(new[] { (0L, 1000009L), (-1L, 1000009L), (0L, 1000009L), (0L, 1000011L), (1L, 1000002L), (0L, 1000009L), (0L, 1000009L) }, before);

        Assert.Equal("would fix: 2 archive-restored account(s) with the restore's female body", state.FixArchiveBodies(apply: false));
        Assert.Equal(before, ids.Select(Body).ToArray());
        Assert.Equal("fixed: 2 archive-restored account(s) with the restore's female body", state.FixArchiveBodies(apply: true));
        Assert.Equal(new[] { (1L, 1000000L), (1L, 1000000L), (0L, 1000009L), (0L, 1000011L), (1L, 1000002L), (0L, 1000009L), (0L, 1000009L) }, ids.Select(Body).ToArray());
        Assert.Equal(1L, ProfileGender(target));
        Assert.Equal(1000000L, (long)state.Store.AccountJson(target)["avatar_id"]!);  // the picture id follows the head, as in a restore
        Assert.Equal("fixed: 0 archive-restored account(s) with the restore's female body", state.FixArchiveBodies(apply: true));
    }
}
