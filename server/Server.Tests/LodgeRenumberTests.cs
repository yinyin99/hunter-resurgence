using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>#1337: lodge ids are global (the game compares them between players): the server grants them from one counter that starts at 10,000,000, and `admin renumber-lodge` moves the lodges it granted
/// under the old per-account rule, which sit in the range of the original lodges, to that counter.</summary>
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

    void Lodge(long account, long id, int type = 5)
    {
        var lodge = O($$"""{"id": {{id}}, "name": "lodge {{id}}", "lodge_type_id": {{type}}, "locked": false, "style_id": 1, "animal_slots": [{"slot_id": 1, "trophy_id": 9}], "weapon_slots": []}""");
        using var con = state.Store.Open(account);
        con.Begin();
        PlayerRows.AddLodge(con, State.LodgeList, id.ToString(), lodge);
        PlayerRows.AddLodge(con, State.LodgeOne, id.ToString(), lodge.DeepClone());
        con.Commit();
    }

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

    /// <summary>Every lodge, trophy and extra row of the accounts, as stored.</summary>
    string Dump(params long[] accounts)
    {
        var rows = new List<string>();
        foreach (var account in accounts)
        {
            using var con = state.Store.Open(account);
            rows.AddRange(con.Rows("SELECT 'l', n, source, id, node FROM lodges WHERE account_id = $a UNION ALL SELECT 't', n, source, id, node FROM trophies WHERE account_id = $a UNION ALL SELECT 'e', 0, path, '', body FROM extras WHERE account_id = $a")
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
        PlayerRows.SetExtra(con, Extras, O("""{"3": {"id": 3, "animal_slots": []}, "41": {"id": 41, "animal_slots": []}}"""));
        con.Commit();
        return (x, y);
    }

    static HashSet<long> Originals(long account) => [41];

    static JsonNode Line(string line) => JsonNode.Parse(line)!;

    [Fact]
    public void TestRenumberMovesEveryReferenceOfAGrantedLodgeAndLeavesTheOthers()
    {
        var (x, y) = Old();
        var lines = state.RenumberLodges(apply: true, Originals);
        Assert.Equal(["{\"account\":" + x + ",\"lodge\":3,\"newId\":10000001,\"rows\":2,\"trophies\":2,\"contents\":true}",
                      "{\"account\":" + y + ",\"lodge\":3,\"newId\":10000002,\"rows\":2,\"trophies\":0,\"contents\":false}",
                      "{\"total\":2,\"applied\":true}"], lines);
        foreach (var source in new[] { State.LodgeList, State.LodgeOne })
            Assert.Equal([10_000_001L, 41, 10_000_000], Ids(x, source));
        Assert.Equal([10_000_002L], Ids(y));
        using var con = state.Store.Open(x);
        Assert.All(con.Rows("SELECT id, node FROM lodges WHERE account_id = $a"), r => Assert.Equal((string)r[0], (string)JsonNode.Parse((string)r[1])!["id"]!.ToJsonString()));  // the node's id is the column's
        var moved = JsonNode.Parse((string)con.Scalar("SELECT node FROM lodges WHERE account_id = $a AND id = '10000001' AND source = ?", State.LodgeOne)!)!.AsObject();
        Assert.Equal("lodge 3", (string)moved["name"]!);  // the lodge itself moves whole
        Assert.Equal(1, (int)moved["style_id"]!);
        Assert.Single(moved["animal_slots"]!.AsArray());
        Assert.Equal([10_000_001L, 10_000_001L], con.Rows("SELECT json_extract(node, '$.lodge_id') FROM trophies WHERE account_id = $a AND id = '21'").Select(r => (long)r[0]));
        Assert.Equal("41", (string)con.Scalar("SELECT json_extract(node, '$.lodge_id') FROM trophies WHERE account_id = $a AND id = '22'")!);  // an original's trophy stays
        Assert.Equal(["10000001", "41"], ((JsonObject)JsonNode.Parse((string)con.Scalar("SELECT body FROM extras WHERE account_id = $a AND path = ?", Extras)!)!).Select(kv => kv.Key).Order().ToArray());
        Assert.Equal(4, Ids(x, State.LodgeOne).Concat(Ids(y, State.LodgeOne)).Distinct().Count());  // no id on two accounts
    }

    [Fact]
    public void TestASecondRenumberChangesNothing()
    {
        var (x, y) = Old();
        state.RenumberLodges(apply: true, Originals);
        var before = Dump(x, y);
        Assert.Equal(["{\"total\":0,\"applied\":true}"], state.RenumberLodges(apply: true, Originals));
        Assert.Equal(["{\"total\":0,\"applied\":false}"], state.RenumberLodges(apply: false, Originals));
        Assert.Equal(before, Dump(x, y));
    }

    [Fact]
    public void TestADryRunWritesNothingAndListsWhatApplyThenDoes()
    {
        var (x, y) = Old();
        var before = Dump(x, y);
        var listed = state.RenumberLodges(apply: false, Originals);
        Assert.Equal(before, Dump(x, y));
        Assert.Equal(3, listed.Count);
        Assert.Equal(listed.Select(l => Line(l).AsObject().Where(kv => kv.Key != "applied").Select(kv => kv.Key + kv.Value).ToArray()),
                     state.RenumberLodges(apply: true, Originals).Select(l => Line(l).AsObject().Where(kv => kv.Key != "applied").Select(kv => kv.Key + kv.Value).ToArray()));
        Assert.Equal([10_000_001L, 41, 10_000_000], Ids(x));
        var one = state.RenumberLodges(apply: false, Originals, only: x);  // an account of its own: nothing left to list
        Assert.Equal(["{\"total\":0,\"applied\":false}"], one);
    }

    [Fact]
    public void TestAnAccountWhoseOriginalsCannotBeReadIsLeftAsItWas()
    {
        var (x, y) = Old();
        var before = Dump(x);
        var lines = state.RenumberLodges(apply: true, account => account == x ? throw new InvalidDataException("bad zip") : Originals(account));
        Assert.Contains("\"error\":\"left as it was (bad zip)\"", lines[0]);
        Assert.Equal(before, Dump(x));
        Assert.Equal([10_000_001L], Ids(y));  // the others go on; the counter has not been used by the skipped account
    }

    [Fact]
    public void TestTheOriginalsOfAnAccountAreTheLodgesOfItsKeptZips()
    {
        var uploads = new Uploads(state, tmp) { MinFreeBytes = 0 };
        var player = state.Store.NextServerId();
        state.CreateAccount(player, "zipped", "76561190000000500");
        var zip = TestZip.Own(uid: "1002", handle: "h").Replace("Inventory_dict.json", Item).Replace("game_user_1002_lodges.json", """[{"id": 61, "name": "mine", "lodge_type_id": 780}]""");
        var id = uploads.Start(player)!;
        uploads.Part(player, id, 0, new MemoryStream(File.ReadAllBytes(zip.Write(tmp, "z.zip")))).GetAwaiter().GetResult();
        Assert.Equal("review", uploads.Finish(player, id).GetAwaiter().GetResult().Kind);
        long row;
        using (var con = state.Store.Open(player)) row = (long)con.Scalar("SELECT MAX(id) FROM uploads WHERE account_id = $a")!;
        Assert.Equal("restored", uploads.Approve(row).Kind);
        player = 1002;  // the restore gives the account the zip's user id
        Lodge(player, 1);  // granted the old way, after the restore
        Lodge(player, 25_000);  // a lodge the zip does not hold
        var archive = new Archive(Path.Combine(tmp, "none.db"));

        Assert.Equal([61L], State.OriginalLodgeIds(state.Store, archive, tmp, player));
        var lines = state.RenumberLodges(apply: true, account => State.OriginalLodgeIds(state.Store, archive, tmp, account), only: player);
        Assert.Equal(["{\"account\":" + player + ",\"lodge\":1,\"newId\":10000000,\"rows\":2,\"trophies\":0,\"contents\":false}",
                      "{\"account\":" + player + ",\"lodge\":25000,\"newId\":10000001,\"rows\":2,\"trophies\":0,\"contents\":false}", "{\"total\":2,\"applied\":true}"], lines);
        Assert.Equal([61L, 10_000_000, 10_000_001], Ids(player).Order().ToArray());
    }
}
