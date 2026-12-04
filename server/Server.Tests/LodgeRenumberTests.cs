using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>#1337: lodge ids are global (the game compares them between players): the server grants them from one counter that starts at 10,000,000, and `admin renumber-lodge` moves the lodges it granted
/// under the old per-account rule, which sit in the range of the original lodges, to that counter. It fails closed: when the proof that a lodge is not an original is incomplete, the account is left alone.</summary>
public class LodgeRenumberTests : StateTestBase
{
    const string Extras = "json_lodge_contents.json", Item = """{"780": [{"id": 9001, "slot": 1, "units": 0, "metadata": {}, "location": null}]}""";  // 780: the rustic lodge item
    int steam;

    public LodgeRenumberTests() => state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false);

    long Account()
    {
        var id = state.Store.NextServerId();
        state.CreateAccount(id, "p" + id, $"7656119{++steam:D10}");
        return id;
    }

    /// <summary>A lodge with both rows; `id` is the stored text (the column), the node's id the same number.</summary>
    void Lodge(long account, string id, int type = 5)
    {
        var lodge = O($$"""{"id": {{id}}, "name": "lodge {{id}}", "lodge_type_id": {{type}}, "locked": false, "style_id": 1, "animal_slots": [{"slot_id": 1, "trophy_id": 9}], "weapon_slots": []}""");
        using var con = state.Store.Open(account);
        con.Begin();
        PlayerRows.AddLodge(con, State.LodgeList, id, lodge);
        PlayerRows.AddLodge(con, State.LodgeOne, id, lodge.DeepClone());
        con.Commit();
    }

    void Lodge(long account, long id, int type = 5) => Lodge(account, id.ToString(), type);

    /// <summary>The account owns the lodge item: the start's pass grants it a lodge unless it has one of that type.</summary>
    void Owns(long account)
    {
        using var con = state.Store.Open(account);
        con.Exec("INSERT INTO items (account_id, guid, item_id, slot, metadata, units) VALUES ($a, 70, 780, 0, '{}', NULL)");
    }

    long[] Ids(long account, string source = State.LodgeList)
    {
        using var con = state.Store.Open(account);
        return [.. con.Rows("SELECT CAST(id AS INTEGER) FROM lodges WHERE account_id = $a AND source = ? ORDER BY n", source).Select(r => (long)r[0])];
    }

    void Run(long account, string sql, params object[] args)
    {
        using var con = state.Store.Open(account);
        con.Exec(sql, args);
    }

    /// <summary>Every lodge, trophy, extra and restore-history row of the accounts, as stored.</summary>
    string Dump(params long[] accounts)
    {
        var rows = new List<string>();
        foreach (var account in accounts)
        {
            using var con = state.Store.Open(account);
            rows.AddRange(con.Rows("SELECT 'l', n, source, id, node FROM lodges WHERE account_id = $a UNION ALL SELECT 't', n, source, id, node FROM trophies WHERE account_id = $a UNION ALL SELECT 'e', 0, path, '', body FROM extras WHERE account_id = $a "
                                    + "UNION ALL SELECT 'r', id, zip_sha256, mode, report FROM restore_audit WHERE account_id = $a")
                .Select(r => $"{account} {string.Join("|", r)}"));
        }
        return string.Join("\n", rows);
    }

    [Fact]
    public void TestNewLodgesTakeOneGlobalCounterFromTenMillionWhateverTheAccountHolds()
    {
        long a = Account(), b = Account(), restored = Account();
        Lodge(restored, 46620);  // an original lodge of another layout: the old rule gave this account 46621
        foreach (var account in new[] { a, b, restored }) Owns(account);
        foreach (var account in new[] { a, b, restored }) state.BackfillLodges(account);
        var granted = new[] { a, b, restored }.Select(account => Ids(account).Max()).ToArray();
        Assert.Equal([10_000_000L, 10_000_001L, 10_000_002L], granted);
        Assert.Equal(granted[0], Ids(a, State.LodgeOne).Single());  // both rows, one id
        state.BackfillLodges(a);
        Assert.Single(Ids(a));  // idempotent
    }

    [Fact]
    public void TestGrantsMadeAtTheSameTimeNeverShareAnId()
    {
        var accounts = Enumerable.Range(0, 12).Select(_ => Account()).ToArray();
        foreach (var account in accounts) Owns(account);
        Parallel.ForEach(accounts, new ParallelOptions { MaxDegreeOfParallelism = 12 }, account => state.BackfillLodges(account));
        var ids = accounts.SelectMany(account => Ids(account)).ToArray();
        Assert.Equal(12, ids.Length);
        Assert.Equal(12, ids.Distinct().Count());
        Assert.All(ids, id => Assert.True(id >= 10_000_000));
    }

    [Fact]
    public void TestAGrantPastWhatTheGameReadsFailsAndWritesNothing()
    {
        var a = Account();
        Lodge(Account(), int.MaxValue - 1L);  // the highest id the game reads, held somewhere
        Owns(a);
        state.BackfillLodges(a);  // the next id would be int.MaxValue: the account's transaction is dropped
        Assert.Empty(Ids(a));
    }

    /// <summary>Two accounts with a lodge 3 granted the old way, one with an original 41 beside it and a lodge already at the new range; trophies and saved contents that name them.</summary>
    (long X, long Y) Old()
    {
        long x = Account(), y = Account();
        foreach (var (account, ids) in new[] { (x, new long[] { 3, 41, 10_000_000 }), (y, [3]) })
            foreach (var id in ids) Lodge(account, id);
        using var con = state.Store.Open(x);
        con.Begin();
        PlayerRows.AddTrophy(con, "/game/user/trophies", "21", O("""{"id": 21, "lodge_id": 3, "slot_id": 4}"""));  // taken down: kept as stored, it names the lodge
        PlayerRows.AddTrophy(con, "/game/user/trophies", "22", O("""{"id": 22, "lodge_id": "41"}"""));  // an original's
        PlayerRows.AddTrophy(con, "/v1/Trophy/list", "21", O("""{"id": 21, "lodge_id": 3}"""));
        PlayerRows.AddTrophy(con, "/game/user/trophies", "23", O("""{"id": 23, "lodge_id": "3"}"""));  // the same whole number as text
        foreach (var other in new[] { "\"3.0\"", "3.0", "\"03\"", "\"abc\"", "30", "null" })  // other values: not this lodge's, never rewritten
            PlayerRows.AddTrophy(con, "/game/user/trophies", "99", O($$"""{"id": 99, "lodge_id": {{other}}}"""));
        PlayerRows.SetExtra(con, Extras, O("""{"3": {"id": 3, "animal_slots": [{"slot_id": 1}]}, "41": {"id": 41, "animal_slots": []}}"""));
        con.Commit();
        return (x, y);
    }

    static HashSet<long> Originals(long account) => [41];

    List<string> Renumber(bool apply, Func<long, HashSet<long>>? originals = null, long? only = null) => state.RenumberLodges(apply, originals ?? Originals, out _, only);

    [Fact]
    public void TestRenumberMovesEveryReferenceOfAGrantedLodgeAndLeavesTheOthers()
    {
        var (x, y) = Old();
        var lines = state.RenumberLodges(apply: true, Originals, out var skipped);
        Assert.Equal(0, skipped);
        Assert.Equal(["{\"account\":" + x + ",\"lodge\":3,\"newId\":10000001,\"rows\":2,\"trophies\":3,\"contents\":true}",
                      "{\"account\":" + y + ",\"lodge\":3,\"newId\":10000002,\"rows\":2,\"trophies\":0,\"contents\":false}",
                      "{\"total\":2,\"skipped\":0,\"applied\":true}"], lines);
        foreach (var source in new[] { State.LodgeList, State.LodgeOne })
            Assert.Equal([10_000_001L, 41, 10_000_000], Ids(x, source));
        Assert.Equal([10_000_002L], Ids(y));
        using var con = state.Store.Open(x);
        Assert.All(con.Rows("SELECT id, node FROM lodges WHERE account_id = $a"), r => Assert.Equal((string)r[0], JsonNode.Parse((string)r[1])!["id"]!.ToJsonString()));  // the node's id is the column's
        var moved = JsonNode.Parse((string)con.Scalar("SELECT node FROM lodges WHERE account_id = $a AND id = '10000001' AND source = ?", State.LodgeOne)!)!.AsObject();
        Assert.Equal("lodge 3", (string)moved["name"]!);  // the lodge itself moves whole
        Assert.Equal(1, (int)moved["style_id"]!);
        Assert.Single(moved["animal_slots"]!.AsArray());
        string Trophy(string source, string id) => (string)con.Scalar("SELECT json_extract(node, '$.lodge_id') || '/' || json_type(node, '$.lodge_id') FROM trophies WHERE account_id = $a AND source = ? AND id = ?", source, id)!;
        Assert.Equal(["10000001/integer", "10000001/integer", "10000001/integer", "41/text"], [Trophy("/game/user/trophies", "21"), Trophy("/v1/Trophy/list", "21"), Trophy("/game/user/trophies", "23"), Trophy("/game/user/trophies", "22")]);
        Assert.Equal(["3.0/text", "3.0/real", "03/text", "abc/text", "30/integer"], con.Rows("SELECT json_extract(node, '$.lodge_id') || '/' || json_type(node, '$.lodge_id') FROM trophies WHERE account_id = $a AND id = '99' ORDER BY n")
            .Select(r => (string)r[0]).Take(5));  // not this lodge's: as stored
        var contents = (JsonObject)JsonNode.Parse((string)con.Scalar("SELECT body FROM extras WHERE account_id = $a AND path = ?", Extras)!)!;
        Assert.Equal(["10000001", "41"], contents.Select(kv => kv.Key).Order().ToArray());
        Assert.Equal(10_000_001, (long)contents["10000001"]!["id"]!);  // the payload's own id moves too: BackfillLodgeContents copies it whole
        Assert.Single(contents["10000001"]!["animal_slots"]!.AsArray());
        Assert.Equal(41, (long)contents["41"]!["id"]!);
        Assert.Equal(4, Ids(x, State.LodgeOne).Concat(Ids(y, State.LodgeOne)).Distinct().Count());  // no id on two accounts
    }

    [Fact]
    public void TestASecondRenumberChangesNothing()
    {
        var (x, y) = Old();
        Renumber(apply: true);
        var before = Dump(x, y);
        Assert.Equal(["{\"total\":0,\"skipped\":0,\"applied\":true}"], Renumber(apply: true));
        Assert.Equal(["{\"total\":0,\"skipped\":0,\"applied\":false}"], Renumber(apply: false));
        Assert.Equal(before, Dump(x, y));
    }

    [Fact]
    public void TestADryRunWritesNothingAndListsWhatApplyThenDoes()
    {
        var (x, y) = Old();
        var before = Dump(x, y);
        var listed = Renumber(apply: false);
        Assert.Equal(before, Dump(x, y));
        Assert.Equal(3, listed.Count);
        static string[] Fields(string line) => [.. JsonNode.Parse(line)!.AsObject().Where(kv => kv.Key != "applied").Select(kv => kv.Key + kv.Value)];
        Assert.Equal(listed.Select(Fields), Renumber(apply: true).Select(Fields));
        Assert.Equal([10_000_001L, 41, 10_000_000], Ids(x));
        Assert.Equal(["{\"total\":0,\"skipped\":0,\"applied\":false}"], Renumber(apply: false, only: x));  // nothing left to list
    }

    [Fact]
    public void TestAnAccountWhoseOriginalsCannotBeReadIsLeftAsItWasAndTheRunSaysItIsIncomplete()
    {
        var (x, y) = Old();
        var before = Dump(x);
        var lines = state.RenumberLodges(apply: true, account => account == x ? throw new InvalidDataException("bad zip") : Originals(account), out var skipped);
        Assert.Equal(1, skipped);
        Assert.Equal("{\"account\":" + x + ",\"skipped\":\"bad zip\"}", lines[0]);
        Assert.Equal("{\"total\":1,\"skipped\":1,\"applied\":true}", lines[^1]);
        Assert.Equal(before, Dump(x));
        Assert.Equal([10_000_001L], Ids(y));  // the others go on; the counter was not used by the skipped account
    }

    [Fact]
    public void TestALodgeWhoseTransactionFailsIsSkippedAndTheOneMovedBeforeItIsReportedAsMoved()
    {
        var z = Account();
        Lodge(z, 3);
        Lodge(z, 5);
        Run(z, "INSERT INTO extras (account_id, path, body) VALUES ($a, ?, ?)", Extras, """{"5": {"id": 5}, "10000001": {"id": 10000001}}""");  // lodge 5 would take 10000001: a saved payload is never overwritten
        var before = Dump(z);
        var lines = state.RenumberLodges(apply: true, _ => [], out var skipped);
        Assert.Equal(1, skipped);
        Assert.Equal(["{\"account\":" + z + ",\"lodge\":3,\"newId\":10000000,\"rows\":2,\"trophies\":0,\"contents\":false}",
                      "{\"account\":" + z + ",\"lodge\":5,\"skipped\":\"the saved lodge contents already hold a lodge 10000001\"}",
                      "{\"total\":1,\"skipped\":1,\"applied\":true}"], lines);
        Assert.Equal([10_000_000L, 5], Ids(z));  // 3 moved (its transaction was committed), 5 untouched
        using var con = state.Store.Open(z);
        Assert.Equal("""{"5": {"id": 5}, "10000001": {"id": 10000001}}""".Replace(" ", ""), ((string)con.Scalar("SELECT body FROM extras WHERE account_id = $a AND path = ?", Extras)!).Replace(" ", ""));
        Assert.NotEqual(before, Dump(z));
    }

    [Fact]
    public void TestALodgeIdThatIsNotAPlainWholeNumberLeavesTheAccountAlone()
    {
        long a = Account(), b = Account();
        Lodge(a, 3);
        Lodge(a, "41.0");  // a list-only original stored as text by an importer: the cast would read it as 41
        Lodge(b, 4);
        var before = Dump(a);
        var lines = Renumber(apply: true, _ => []);
        Assert.Contains("\"skipped\":\"lodge id '41.0' is not a plain whole number\"", lines[0]);
        Assert.Equal(before, Dump(a));
        Assert.Equal([10_000_000L], Ids(b));
    }

    [Fact]
    public void TestAFullRestoreBetweenTheJudgingAndTheWriteIsNeverRewrittenAndWritesNothingElse()
    {
        var (x, y) = Old();
        // while the account is judged (its originals are read), a restore replaces the granted lodge 3 of x with an original of the same number, and one of y's lodge goes away with its trophies' target
        var lines = Renumber(apply: true, account =>
        {
            if (account == x)
            {
                Run(x, "DELETE FROM lodges WHERE account_id = $a AND id = '3'");
                Lodge(x, 3, type: 780);
                Run(x, "INSERT INTO restore_audit (account_id, ts, zip_sha256, mode, report) VALUES ($a, 1, 'archive:9', 'merge', '')");
            }
            else Run(y, "DELETE FROM lodges WHERE account_id = $a AND id = '3'");
            return Originals(account);
        });
        Assert.Equal(["{\"account\":" + x + ",\"lodge\":3,\"skipped\":\"the account was restored or claimed since it was judged\"}",
                      "{\"account\":" + y + ",\"lodge\":3,\"skipped\":\"its rows changed since it was judged\"}",
                      "{\"total\":0,\"skipped\":2,\"applied\":true}"], lines);
        Assert.Equal([41L, 10_000_000, 3], Ids(x));  // the restored lodge 3 is as it was restored
        using var con = state.Store.Open(x);
        Assert.Equal("lodge 3", (string)JsonNode.Parse((string)con.Scalar("SELECT node FROM lodges WHERE account_id = $a AND id = '3' AND source = ?", State.LodgeList)!)!["name"]!);
        Assert.Equal(3, (long)con.Scalar("SELECT json_extract(node, '$.lodge_id') FROM trophies WHERE account_id = $a AND source = '/game/user/trophies' AND id = '21'")!);  // no dependent write
        Assert.True(((string)con.Scalar("SELECT body FROM extras WHERE account_id = $a AND path = ?", Extras)!).Contains("\"3\""));
        Assert.Empty(Ids(y));
    }

    // ---- the selector: what the account's restore history proves

    /// <summary>A restore the way an upload makes it: the account takes the zip's user id (1002) and the zip is kept under restores/1002/. Returns the zip's name and path. `detail`: the zip also holds this single reply of lodge 61.
    /// `outcome`: the approve's kind (anything but "restored" returns no zip).</summary>
    (string Name, string Path) Restore(string lodges = """[{"id": 61, "name": "mine", "lodge_type_id": 780}]""", string? detail = null, string outcome = "restored")
    {
        var uploads = new Uploads(state, tmp) { MinFreeBytes = 0 };
        var player = state.Store.NextServerId();
        state.CreateAccount(player, "zipped", "76561190000000500");
        var zip = TestZip.Own(uid: "1002", handle: "h").Replace("Inventory_dict.json", Item).Replace("game_user_1002_lodges.json", lodges);
        if (detail is not null) zip.Reply("game_user_1002_lodges_61.json", "/game/user/1002/lodges/61", detail);
        var path = zip.Write(tmp, "z.zip");
        var id = uploads.Start(player)!;
        uploads.Part(player, id, 0, new MemoryStream(File.ReadAllBytes(path))).GetAwaiter().GetResult();
        Assert.Equal("review", uploads.Finish(player, id).GetAwaiter().GetResult().Kind);
        long row;
        using (var con = state.Store.Open(player)) row = (long)con.Scalar("SELECT MAX(id) FROM uploads WHERE account_id = $a")!;
        Assert.Equal(outcome, uploads.Approve(row).Kind);
        if (outcome != "restored") return default;
        var kept = Directory.GetFiles(Path.Combine(tmp, "restores", "1002"), "*.zip").Single(z => !z.EndsWith(".pictures.zip"));
        return (Path.GetFileName(kept), kept);
    }

    [Fact]
    public void TestARestoreOfALodgeIdInTheServersRangeIsRefusedAndWritesNothing()
    {
        Restore("""[{"id": "0010000000", "name": "forged", "lodge_type_id": 780}]""", outcome: "refused");  // the counter reads a stored id's leading whole number: 10,000,000
        Assert.False(state.Store.AccountExists(1002));  // the account did not take the zip's user id
        Assert.False(Directory.Exists(Path.Combine(tmp, "restores", "1002")));  // nor was the zip kept for it
        Assert.All(new[] { "10000000", " +2147483646x", "99999999999999999999" }, id => Assert.True(State.InServerLodgeRange(id)));
        Assert.All(new[] { "9999999", "46620", "abc", "-10000000", "1e8" }, id => Assert.False(State.InServerLodgeRange(id)));
    }

    [Fact]
    public void TestARestoreOfALodgeWhoseRowHoldsAnIdInTheServersRangeIsRefused()
    {
        Restore(detail: """{"id": 10000000, "name": "mine", "lodge_type_id": 780}""", outcome: "refused");  // lodge 61's single reply, with an id of the range inside it
        Assert.False(state.Store.AccountExists(1002));
    }

    Archive NoArchive => new(Path.Combine(tmp, "none.db"));

    List<string> RealRenumber(Archive archive, long only) => state.RenumberLodges(apply: true, account => State.OriginalLodgeIds(state.Store, archive, tmp, account), out _, only);

    [Fact]
    public void TestTheOriginalsOfAnAccountAreTheLodgesOfItsKeptZips()
    {
        Restore();
        Lodge(1002, 1);  // granted the old way, after the restore
        Lodge(1002, 25_000);  // a lodge the zip does not hold
        Assert.Equal([61L], State.OriginalLodgeIds(state.Store, NoArchive, tmp, 1002));
        var lines = RealRenumber(NoArchive, 1002);
        Assert.Equal(["{\"account\":1002,\"lodge\":1,\"newId\":10000000,\"rows\":2,\"trophies\":0,\"contents\":false}",
                      "{\"account\":1002,\"lodge\":25000,\"newId\":10000001,\"rows\":2,\"trophies\":0,\"contents\":false}", "{\"total\":2,\"skipped\":0,\"applied\":true}"], lines);
        Assert.Equal([61L, 10_000_000, 10_000_001], Ids(1002).Order().ToArray());
    }

    [Fact]
    public void TestAKeptZipThatIsGoneLeavesTheAccountAlone()
    {
        var (_, path) = Restore();  // restores lodge 61, an original that only the zip proves
        File.Delete(path);  // the kept zip of the restore history is gone
        var before = Dump(1002);
        var lines = RealRenumber(NoArchive, 1002);
        Assert.Contains("\"skipped\":\"the kept zip ", lines[0]);
        Assert.Contains(" of this account's restore history is missing\"", lines[0]);
        Assert.Equal(before, Dump(1002));
        Assert.Equal([61L], Ids(1002).Where(id => id < 10_000_000));
    }

    [Fact]
    public void TestALodgeARestoreWroteIsNeverTakenForAGrantWhenNoSourceShowsIt()
    {
        Restore(detail: """{"id": 61, "name": "mine", "lodge_type_id": 780, "animal_slots": [], "weapon_slots": []}""");  // the real restore writes lodge 61's list row and single row
        Lodge(1002, 62);  // granted the old way
        var before = Ids(1002, State.LodgeOne);
        var lines = state.RenumberLodges(apply: true, _ => [], out var skipped, 1002);  // sources that no longer show 61
        Assert.Equal(1, skipped);
        Assert.Equal(["{\"account\":1002,\"lodge\":61,\"skipped\":\"it is in none of the account's sources, but its rows are not the two a grant writes\"}",
                      "{\"account\":1002,\"lodge\":62,\"newId\":10000000,\"rows\":2,\"trophies\":0,\"contents\":false}", "{\"total\":1,\"skipped\":1,\"applied\":true}"], lines);
        Assert.Equal([61L, 10_000_000], Ids(1002, State.LodgeOne));
        Assert.Equal([61L, 62], before);
    }

    [Fact]
    public void TestAReplacementZipUnderTheAuditedNameIsNoProofAndLeavesTheAccountAlone()
    {
        var (_, kept) = Restore();  // restores lodge 61, which only the zip proves
        var other = TestZip.Own(uid: "1002", handle: "h").Replace("game_user_1002_lodges.json", "[]").Write(tmp, "other.zip");  // another valid backup of the same player, without that lodge
        File.Copy(other, kept, overwrite: true);
        var before = Dump(1002);
        var lines = RealRenumber(NoArchive, 1002);
        Assert.Contains("is not the zip of this account's restore history (its SHA-256 differs)", lines[0]);
        Assert.Equal(before, Dump(1002));
        Assert.Equal([61L], Ids(1002).Where(id => id < 10_000_000));
    }

    [Fact]
    public void TestAZipInTheFolderWhoseLodgeFileIsDamagedOrMissingLeavesTheAccountAlone()
    {
        var (_, kept) = Restore();
        var extra = Path.Combine(Path.GetDirectoryName(kept)!, "extra.zip");  // evidence the history does not name is read too: damaged, it is doubt
        File.Copy(kept, extra);
        using (var zip = ZipFile.Open(extra, ZipArchiveMode.Update))  // the lodge reply no longer matches the manifest's checksum
        {
            zip.GetEntry("game_user_1002_lodges.json")!.Delete();
            using var w = new StreamWriter(zip.CreateEntry("game_user_1002_lodges.json").Open());
            w.Write("""[{"id": 61, "name": "changed"}]""");
        }
        var before = Dump(1002);
        var lines = RealRenumber(NoArchive, 1002);
        Assert.Contains("reads lodges only in part", lines[0]);
        Assert.Contains("game_user_1002_lodges.json", lines[0]);
        Assert.Equal(before, Dump(1002));

        using (var zip = ZipFile.Open(extra, ZipArchiveMode.Update)) zip.GetEntry("game_user_1002_lodges.json")!.Delete();  // listed in the manifest, not in the zip
        Assert.Contains("reads lodges only in part", RealRenumber(NoArchive, 1002)[0]);
        Assert.Equal(before, Dump(1002));
    }

    [Fact]
    public void TestAListOnlyOriginalWithAFractionalIdIsNotReadAsAGrantedLodge()
    {
        Restore("""[{"id": 41.0, "name": "mine", "lodge_type_id": 780}]""");  // the importer stores the list row's id as the text `41.0`
        var before = Dump(1002);
        Assert.Contains("lodge id '41.0' is not a plain whole number", RealRenumber(NoArchive, 1002)[0]);  // the cast of the stored text is 41: it is not judged by it
        Assert.Equal(before, Dump(1002));
        Assert.Contains("lodge id '41.0' is not a whole number", Assert.Throws<InvalidDataException>(() => State.OriginalLodgeIds(state.Store, NoArchive, tmp, 1002)).Message);  // nor is the zip's
    }

    string ArchivePath => Path.Combine(tmp, "archive.db");

    /// <summary>An archive with one profile (3001) holding a lodge list; `lodges` is the list's body, `extra` more rows of the profile as (path, endpoint, params JSON, body).</summary>
    Archive MakeArchive(string? lodges, params (string Path, string Endpoint, string Params, string Body)[] extra)
    {
        using var con = new SqliteConnection($"Data Source={ArchivePath};Pooling=False");
        con.Open();
        void Exec(string sql, params (string, object)[] ps)
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (k, v) in ps) cmd.Parameters.AddWithValue(k, v);
            cmd.ExecuteNonQuery();
        }
        Exec("CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT); INSERT INTO meta VALUES ('format', '1');"
             + "CREATE TABLE player(uid INTEGER PRIMARY KEY, handle TEXT NOT NULL, hostname TEXT NOT NULL, hunterscore INTEGER NOT NULL);"
             + "CREATE TABLE reply(uid INTEGER NOT NULL, path TEXT NOT NULL, endpoint TEXT NOT NULL, params TEXT NOT NULL, status INTEGER NOT NULL, body BLOB NOT NULL, PRIMARY KEY(uid, path));"
             + "INSERT INTO player VALUES (3001, 'Alpha', 'alpha', 500);");
        void Reply(string path, string endpoint, string p, string body) =>
            Exec("INSERT INTO reply VALUES (3001, $p, $e, $q, 200, $b)", ("$p", path), ("$e", endpoint), ("$q", p), ("$b", Encoding.UTF8.GetBytes(body)));
        Reply("Inventory_dict__user_id=3001.json", "/v1/Inventory/dict", """{"user_id":"3001"}""", """{"500":[{"id":9001,"slot":1,"units":3,"metadata":{}}]}""");
        if (lodges is not null) Reply("game_user_3001_lodges.json", "/game/user/3001/lodges", "{}", lodges);
        foreach (var (path, endpoint, p, body) in extra) Reply(path, endpoint, p, body);
        return new Archive(ArchivePath);
    }

    /// <summary>An account that claimed profile 3001 (its audit says the source offered `offered` lodge rows): the `restored` lodges as the claim of a profile whose lodge list had no single replies writes them (list rows), and lodge 2 granted.</summary>
    long ClaimedAccount(int offered = 1, long[]? restored = null)
    {
        var account = Account();
        Run(account, "INSERT INTO restore_audit (account_id, ts, zip_sha256, mode, report) VALUES ($a, 1, 'archive:3001', 'public by handle', ?)", $"stored: items 1, wallet 2, skills 0, profile 1, statistics 0, achievements 0, trophies 0, lodges {offered}, extras 0, loadouts 0");
        using var con = state.Store.Open();
        con.Exec("INSERT INTO claims (account_id, archived_uid, handle, hunterscore, state, ts, note, keep_handle) VALUES (?, 3001, 'Alpha', 500, 'restored', 1, '', 0)", account);
        foreach (var id in restored ?? [61])
            Run(account, "INSERT INTO lodges (account_id, source, id, node) VALUES ($a, ?, ?, ?)", State.LodgeList, id.ToString(), $$"""{"id": {{id}}, "name": "Lodge"}""");
        Lodge(account, 2);  // granted
        return account;
    }

    [Fact]
    public void TestAnArchivedProfileThatIsReadInFullProvesItsLodgesAndAnythingElseMoves()
    {
        var archive = MakeArchive("""[{"id": 61, "name": "Lodge"}]""");
        var account = ClaimedAccount();
        Assert.Equal([61L], State.OriginalLodgeIds(state.Store, archive, tmp, account));
        Assert.Equal(["{\"account\":" + account + ",\"lodge\":2,\"newId\":10000000,\"rows\":2,\"trophies\":0,\"contents\":false}", "{\"total\":1,\"skipped\":0,\"applied\":true}"], RealRenumber(archive, account));
    }

    [Fact]
    public void TestAnAuditThatCountedTheListAndTheSingleRowOfALodgeNeedsNothingMore()
    {
        var archive = MakeArchive("""[{"id": 61, "name": "Lodge"}]""", ("game_user_3001_lodges_61.json", "/game/user/3001/lodges/61", "{}", """{"id": 61, "animal_slots": []}"""));
        var account = ClaimedAccount(offered: 2);  // one lodge, two rows: what every restore counted
        Assert.Equal(["{\"account\":" + account + ",\"lodge\":2,\"newId\":10000000,\"rows\":2,\"trophies\":0,\"contents\":false}", "{\"total\":1,\"skipped\":0,\"applied\":true}"], RealRenumber(archive, account));
    }

    [Fact]
    public void TestAListRowAndADetailRowOfOneLodgeDoNotStandInForAMissingOriginal()
    {
        // the claim offered two list rows (61 and 62); the archive now lists only 62 and also has its detail reply: two rows, as many as offered, one lodge
        var archive = MakeArchive("""[{"id": 62, "name": "Lodge"}]""", ("game_user_3001_lodges_62.json", "/game/user/3001/lodges/62", "{}", """{"id": 62, "animal_slots": []}"""));
        var account = ClaimedAccount(offered: 2, restored: [61, 62]);
        Assert.Equal(["{\"account\":" + account + ",\"lodge\":61,\"skipped\":\"it is in none of the account's sources, but its rows are not the two a grant writes\"}",
                      "{\"account\":" + account + ",\"lodge\":2,\"newId\":10000000,\"rows\":2,\"trophies\":0,\"contents\":false}", "{\"total\":1,\"skipped\":1,\"applied\":true}"], RealRenumber(archive, account));
        Assert.Equal([61L, 62, 10_000_000], Ids(account));  // lodge 61 stays; only the granted lodge moved
    }

    [Fact]
    public void TestAnArchiveThatLacksTheClaimedProfileOrReturnsItOnlyInPartLeavesTheAccountAlone()
    {
        var account = ClaimedAccount();
        var before = Dump(account);
        Assert.Contains("the archive has no replies of profile 3001", RealRenumber(NoArchive, account)[0]);  // no archive file at all
        Assert.Equal(before, Dump(account));
        var partial = MakeArchive("""[{"id": 61, "name": "Lodge"}]""", ("Gallery_list.json", "/v1/Gallery/list", "not json at all", "{}"));  // a row whose params cannot be read is skipped by the reader
        Assert.Contains("read only in part", RealRenumber(partial, account)[0]);
        Assert.Equal(before, Dump(account));
        File.Delete(ArchivePath);
        var broken = MakeArchive("""{"id": 61, "name": "cut off""");  // the lodge list is not JSON
        Assert.Contains("reads lodges only in part", RealRenumber(broken, account)[0]);
        Assert.Equal(before, Dump(account));
        File.Delete(ArchivePath);
        Assert.Contains("offered 1 lodge row(s)", RealRenumber(MakeArchive(null), account)[0]);  // only the lodge reply is gone: the profile still has other replies
        Assert.Equal(before, Dump(account));
        File.Delete(ArchivePath);
        Assert.Contains("offered 1 lodge row(s)", RealRenumber(MakeArchive("""{"id": 61, "name": "an object, not a list"}"""), account)[0]);  // a reply the reader maps to no lodge
        Assert.Equal(before, Dump(account));
        File.Delete(ArchivePath);
        Assert.Contains("the archive has no replies of profile 3001", RealRenumber(MakeArchiveWithoutReplies(), account)[0]);  // the player is listed, none of its replies is there
        Assert.Equal(before, Dump(account));
    }

    Archive MakeArchiveWithoutReplies()
    {
        var archive = MakeArchive("[]");
        using var con = new SqliteConnection($"Data Source={ArchivePath};Pooling=False");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "DELETE FROM reply";
        cmd.ExecuteNonQuery();
        return archive;
    }

    [Fact]
    public void TestADryRunRejectsWhatApplyRejectsAndPredictsTheIdsApplyThenTakes()
    {
        long a = Account(), b = Account();
        Lodge(a, 3);
        Lodge(a, 5);  // two saved payloads that both read as lodge 5: ambiguous
        Lodge(a, 7);
        Run(a, "INSERT INTO extras (account_id, path, body) VALUES ($a, ?, ?)", Extras, """{"5": {"id": 5}, "05": {"id": 5}}""");
        Lodge(b, 4);
        Run(b, "UPDATE lodges SET node = 'null' WHERE account_id = $a AND source = ?", State.LodgeOne);  // a JSON null single row: no lodge to rewrite
        var before = Dump(a, b);
        var listed = Renumber(apply: false);
        Assert.Equal(before, Dump(a, b));
        Assert.Equal(["{\"account\":" + a + ",\"lodge\":3,\"newId\":10000000,\"rows\":2,\"trophies\":0,\"contents\":false}",
                      "{\"account\":" + a + ",\"lodge\":5,\"skipped\":\"the saved lodge contents hold lodge 5 under more than one key (5, 05)\"}",
                      "{\"account\":" + a + ",\"lodge\":7,\"newId\":10000001,\"rows\":2,\"trophies\":0,\"contents\":false}",  // the failed lodge took no id
                      "{\"account\":" + b + ",\"lodge\":4,\"skipped\":\"a lodge row is not an object\"}",
                      "{\"total\":2,\"skipped\":2,\"applied\":false}"], listed);
        var applied = Renumber(apply: true);
        Assert.Equal(listed.Select(l => l.Replace("\"applied\":false", "\"applied\":true")), applied);
        Assert.Equal([10_000_000L, 5, 10_000_001], Ids(a));
    }

    [Fact]
    public void TestASavedContentsKeyIsFoundTheWayBackfillReadsItAndAnAliasOfTheNewIdBlocksTheMove()
    {
        var a = Account();
        Lodge(a, 3);
        Run(a, "INSERT INTO extras (account_id, path, body) VALUES ($a, ?, ?)", Extras, """{"03": {"id": 3, "animal_slots": []}}""");
        Assert.Equal(["{\"account\":" + a + ",\"lodge\":3,\"newId\":10000000,\"rows\":2,\"trophies\":0,\"contents\":true}", "{\"total\":1,\"skipped\":0,\"applied\":true}"], Renumber(apply: true));
        using (var con = state.Store.Open(a))
            Assert.Equal("""{"10000000":{"id":10000000,"animal_slots":[]}}""", ((string)con.Scalar("SELECT body FROM extras WHERE account_id = $a AND path = ?", Extras)!).Replace(" ", ""));  // the stranded `03` would have been lodge 3's for the backfill

        var b = Account();
        Lodge(b, 3);
        Run(b, "INSERT INTO extras (account_id, path, body) VALUES ($a, ?, ?)", Extras, """{"010000001": {"id": 1}}""");  // reads as lodge 10000001, the id b's lodge would take
        var lines = Renumber(apply: true, only: b);
        Assert.Contains("already hold a lodge 10000001", lines[0]);
        Assert.Equal([3L], Ids(b));
    }

    // ---- the command's database

    [Fact]
    public void TestAStoreOpenedWithoutMigratingTakesNoWriteLockAndRefusesAMissingOrOldDatabase()
    {
        var missing = Path.Combine(tmp, "missing.db");
        Assert.Throws<InvalidOperationException>(() => new Store(missing, null, upkeep: false, migrate: false));
        Assert.False(File.Exists(missing));  // not created

        using var watcher = state.Store.Open();
        long Version() => (long)watcher.Scalar("PRAGMA data_version")!;
        var before = Version();
        var readOnly = new Store(Db, null, upkeep: false, migrate: false);
        using (var con = readOnly.Open()) Assert.Equal((long)Store.Version, con.Scalar("PRAGMA user_version"));
        Assert.Equal(before, Version());

        var old = Path.Combine(tmp, "old.db");
        using (var con = new Store(old, null, upkeep: false).Open()) con.Exec("PRAGMA user_version = 53");
        Assert.Contains("schema 53", Assert.Throws<InvalidOperationException>(() => new Store(old, null, upkeep: false, migrate: false)).Message);
    }

    [Fact]
    public void TestACommandsStateDoesNotSeedTheLocalAccountOfADatabaseThatLacksIt()
    {
        var path = Path.Combine(tmp, "noaccount.db");
        State Open(bool migrate) => new(path, Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false, upkeep: migrate, migrate: migrate);
        var first = Open(true);  // a current-schema database ...
        using (var con = first.Store.Open()) con.Exec("DELETE FROM accounts");  // ... without the connect's local account
        using var watcher = first.Store.Open();
        long Version() => (long)watcher.Scalar("PRAGMA data_version")!;
        var before = Version();
        var command = Open(false);
        Assert.Empty(command.Store.AccountIds());  // not created
        Assert.Equal(before, Version());  // not a write
    }
}
