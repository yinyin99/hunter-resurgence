using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>A player's own rename (#1268): the cooldown, the free first rename, the reserved old handle, the refusals and the page's routes.</summary>
public class SelfRenameTests : StateTestBase
{
    const long Day = 86400, T0 = 1_800_000_000;
    static readonly JsonObject Cfg = new(Replay.HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));
    long now = T0;

    public SelfRenameTests()
    {
        state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false) { Clock = () => now };
        state.CreateAccount(8, "second");
        state.CreateAccount(9, "ninth");
    }

    (string Status, long Until) Own(long account, string handle, bool apply = true) => Handles.Own(state, account, handle, apply);

    long History(string kind) { using var con = state.Store.Open(); return (long)con.Scalar("SELECT COUNT(*) FROM handle_history WHERE kind = ?", kind)!; }

    [Fact]
    public void TheFirstRenameIsFreeThenOneEveryThirtyDaysWithNoMaximum()
    {
        Assert.Equal(("ok", 0), Own(8, "Alpha", apply: false));  // a check writes nothing
        Assert.Equal("second", state.Store.HandleOf(8));
        Assert.Equal(0, History("self"));

        Assert.Equal(("ok", 0), Own(8, "Alpha"));  // the first one, at once after sign-up
        Assert.Equal("Alpha", state.Store.HandleOf(8));
        Assert.Equal("Alpha", (string?)state.Store.AccountJson(8)["handle"]);  // what the game's next connect carries
        Assert.Equal("Alpha", (string?)state.MeReply(8, new JsonObject())!["handle"]);
        Assert.Equal("Alpha", (string?)state.PublicUser(8)["handle"]);

        now = T0 + 10 * Day;
        Assert.Equal(("cooldown", T0 + 30 * Day), Own(8, "Beta"));  // the date it becomes possible
        now = T0 + 30 * Day - 1;
        Assert.Equal(("cooldown", T0 + 30 * Day), Own(8, "Beta"));
        Assert.Equal("Alpha", state.Store.HandleOf(8));
        now = T0 + 30 * Day;
        Assert.Equal(("ok", 0), Own(8, "Beta"));

        for (var i = 0; i < 5; i++)  // no maximum
        {
            now += 30 * Day;
            Assert.Equal(("ok", 0), Own(8, $"Name{i}"));
        }
        Assert.Equal(7, History("self"));
        Assert.Equal(T0 + 180 * Day, (long)state.Store.LastSelfRename(8)!);
    }

    [Fact]
    public void TheCooldownIsPerAccountAndTheOperatorsRenameNeitherStartsNorWaitsForIt()
    {
        Assert.Equal(("ok", 0), Own(8, "Alpha"));
        Assert.Equal(("ok", 0), Own(9, "Tenth"));  // another player's own rename is free too
        Assert.Equal(200, AdminApi.Rename(state, "8", "ByOperator", apply: true).Status);  // the cooldown of 8 is running: the operator's rename ignores it
        Assert.Equal("ByOperator", state.Store.HandleOf(8));
        Assert.Equal(("cooldown", T0 + 30 * Day), Own(8, "Again"));  // and did not restart it

        state.CreateAccount(10, "tenth2");
        Assert.Equal(200, AdminApi.Rename(state, "10", "ByOperator10", apply: true).Status);
        Assert.Equal(("ok", 0), Own(10, "Mine"));  // an operator's rename was not his own: his first is still free
        Assert.Equal(2, History("admin"));
    }

    [Fact]
    public void AHandleANewOwnerLeftIsReservedForHimForTheCooldownAndThenFree()
    {
        Assert.Equal(("ok", 0), Own(8, "Alpha"));
        Assert.Equal(("taken", 0), Own(9, "second"));  // reserved for 8, and said as taken: a check never tells that a name was left lately
        Assert.Equal(("taken", 0), Own(9, "SECOND"));  // any case
        Assert.Equal(409, AdminApi.Rename(state, "9", "second", apply: true).Status);  // the operator's rename respects it
        Assert.True(state.Store.Reserved("Second", null, now, state.RenameCooldownDays));  // a sign-up cannot take it
        Assert.False(state.Store.Reserved("Second", 8, now, state.RenameCooldownDays));  // its owner can
        Assert.Equal("second", state.Store.FormerHandle(8, now, 30));
        Assert.Null(state.Store.FormerHandle(9, now, 30));
        Assert.Equal("ninth", state.Store.HandleOf(9));

        now = T0 + 30 * Day - 1;
        Assert.Equal(("taken", 0), Own(9, "second"));
        Assert.Equal("second", state.Store.FormerHandle(8, now, 30));
        now = T0 + 30 * Day;  // exactly the period: free
        Assert.False(state.Store.Reserved("second", null, now, 30));
        Assert.Null(state.Store.FormerHandle(8, now, 30));
        Assert.Equal(("ok", 0), Own(9, "second"));
    }

    [Fact]
    public void ThePlayerCanTakeHisOldHandleBack()
    {
        Assert.Equal(200, AdminApi.Rename(state, "8", "Alpha", apply: true).Status);  // not his own rename: no cooldown
        now = T0 + Day;
        Assert.Equal(("ok", 0), Own(8, "second"));
        Assert.Equal("second", state.Store.HandleOf(8));
        Assert.Equal("Alpha", state.Store.FormerHandle(8, now, 30));
    }

    [Fact]
    public void ACooldownOfZeroDaysMeansNoLimitAndNoReservation()
    {
        state.RenameCooldownDays = 0;
        Assert.Equal(("ok", 0), Own(8, "Alpha"));
        Assert.Equal(("ok", 0), Own(8, "Beta"));
        Assert.Equal(("ok", 0), Own(9, "second"));  // nothing is reserved
        Assert.Equal(("ok", 0), Own(9, "Alpha"));
    }

    [Fact]
    public void ATakenInvalidOrUnchangedHandleIsRefusedWithTheReasonAndNothingChanges()
    {
        foreach (var (handle, status) in new[] { ("ninth", "taken"), ("NINTH", "taken"), ("x", "invalid"), ("bad name", "invalid"), ("-dash", "invalid"), ("", "invalid"), ("second", "same"), ("  second ", "same") })
            Assert.Equal((status, 0), Own(8, handle));
        Assert.Equal(("second", "ninth"), (state.Store.HandleOf(8), state.Store.HandleOf(9)));
        Assert.Equal(0, History("self"));
        Assert.Null(state.Store.LastSelfRename(8));  // a refusal does not start the cooldown
        Assert.Equal(("ok", 0), Own(8, "SECOND"));  // a case-only change is a rename
        Assert.Equal(("ok", 0), Own(9, " Spaced "));  // the form's spaces are not part of the name
        Assert.Equal("Spaced", state.Store.HandleOf(9));
    }

    [Fact]
    public void ARenameWaitsWhileAHuntIsOpenTheAccountIsBannedOrItsClaimIsUnderReview()
    {
        using (var con = state.Store.Open(8))
            con.Exec("INSERT INTO expeditions (account_id, start_ts, end_ts, last_seen) VALUES ($a, ?, NULL, ?)", now - 500, now - 10);
        Assert.Equal(("hunt", 0), Own(8, "Alpha"));
        Assert.Equal(("hunt", 0), Own(8, "Alpha", apply: false));
        now += State.HEARTBEAT_TIMEOUT + 1;  // the game stopped talking: the hunt is over
        Assert.Equal(("ok", 0), Own(8, "Alpha"));

        using (var con = state.Store.Open(9))
        {
            con.Exec("INSERT INTO claims (account_id, archived_uid, handle, hunterscore, state, ts, note, keep_handle) VALUES ($a, 77, 'Old', 0, 'waiting', 0, '', 0)");
            Assert.Equal(("claim", 0), Own(9, "Beta"));
            con.Exec("UPDATE claims SET state = 'restored' WHERE account_id = $a");
        }
        Assert.Equal(("ok", 0), Own(9, "Beta"));

        state.CreateAccount(10, "tenth");
        using (var con = state.Store.Open())
            con.Exec("UPDATE accounts SET banned = 1 WHERE id = 10");
        Assert.Equal(("banned", 0), Own(10, "Gamma"));
        Assert.Equal("tenth", state.Store.HandleOf(10));
    }

    [Fact]
    public void AWaitingBackupZipBlocksARenameLikeAWaitingClaim()
    {
        using (var con = state.Store.Open(8))
            con.Exec("INSERT INTO uploads (account_id, ts, zip_sha256, user_id, note) VALUES ($a, 0, 'x', 7, '')");
        Assert.Equal(("claim", 0), Own(8, "Alpha"));
        using (var con = state.Store.Open(8))
            con.Exec("DELETE FROM uploads WHERE account_id = $a");  // decided
        Assert.Equal(("ok", 0), Own(8, "Alpha"));
    }

    [Fact]
    public void DeletingTheAccountDropsItsHistoryAndAReIdMovesIt()
    {
        Assert.Equal(("ok", 0), Own(8, "Alpha"));
        using (var con = state.Store.Open(8))
        {
            con.Begin();
            Restorer.Adopt(con, 8, 88);
            con.Commit();
        }
        Assert.Equal("second", state.Store.FormerHandle(88, now, 30));
        Assert.Null(state.Store.FormerHandle(8, now, 30));
        Assert.Equal(("taken", 0), Own(9, "second"));  // still reserved for him under the new id

        state.Store.DeleteAccount(88);
        Assert.False(state.Store.Reserved("second", null, now, 30));  // gone with the account
    }

    [Fact]
    public void ARenameOutsideAHuntLeavesTheRunningGamesTokensWorkingAndItsNextConnectNamesTheNewHandle()
    {
        var token = state.Store.CreateToken(8);  // the game was started (a lodge, the store): no hunt is open
        Assert.Equal(8L, state.Store.ResolveToken(token));
        Assert.Equal(("ok", 0), Own(8, "Alpha"));
        Assert.Equal(8L, state.Store.ResolveToken(token));  // tokens name the account by id, not by handle
        Assert.Equal("Alpha", (string?)JsonNode.Parse(state.ConnectReply(8))!["account"]!["handle"]);
        Assert.NotNull(JsonNode.Parse(state.HeartbeatReply(8, "{\"events\": []}"u8.ToArray()))!["updates"]);  // the game's next calls are answered as before
    }

    [Fact]
    public async Task TheRenameRouteIsLimitedPerAccountAndAProbeOfNamesGetsOnlyTakenForAReservedOne()
    {
        var table = new Replay.HarTable();
        table.Entries[new("POST", "gameserver.test", Replay.CONNECT, null)] = new Replay.Hit(2, "", 200, [], "{}"u8.ToArray());
        await using var server = await Loopback.StartAsync(new Replay.Game(table, Cfg, state, tmp), tmp);
        Assert.Equal(("ok", 0), Own(8, "Alpha"));  // "second" is reserved for 8
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={state.Store.CreateWebSession(9, TimeSpan.FromHours(1))}");
        Task<Reply> Check(string name) => server.SendAsync("POST", "web.test", "/account/rename", [cookie, ("X-Requested-With", "XMLHttpRequest")], Encoding.ASCII.GetBytes($"handle={name}&check=1"));
        Assert.Equal("taken", (string)JsonNode.Parse((await Check("second")).Body)!["status"]!);  // the same word as for a name in use
        for (var i = 1; i < State.RenamesPerHour; i++) Assert.Equal(409, (await Check("second")).Status);
        var limited = await Check("second");
        Assert.Equal((429, "rate_limited"), (limited.Status, (string)JsonNode.Parse(limited.Body)!["status"]!));
        Assert.Equal("ninth", state.Store.HandleOf(9));
        now += 3600;  // the hour is over
        Assert.Equal(409, (await Check("second")).Status);
    }

    [Fact]
    public void ADatabaseWithoutTheHistoryTableGetsItAtTheNextStart()
    {
        var file = Path.Combine(tmp, "older.db");
        var store = new Store(file);
        store.CreateAccount(5, "old", new JsonObject());
        using (var con = store.Open())
            con.Exec("DROP TABLE handle_history");  // user_version stays at Store.Version: the table is guarded by its own IF NOT EXISTS
        var migrated = new Store(file);
        Assert.False(migrated.Reserved("old", null, T0, 30));
        Assert.Null(migrated.LastSelfRename(5));
    }

    [Fact]
    public async Task TheRoutesCheckRenameAndSayWhenTheNextRenameIsPossible()
    {
        var table = new Replay.HarTable();
        table.Entries[new("POST", "gameserver.test", Replay.CONNECT, null)] = new Replay.Hit(2, "", 200, [], "{}"u8.ToArray());
        await using var server = await Loopback.StartAsync(new Replay.Game(table, Cfg, state, tmp), tmp);
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={state.Store.CreateWebSession(8, TimeSpan.FromHours(1))}");
        var viewer = ("Cookie", $"{SignIn.SessionCookie}={state.Store.CreateWebSession(9, TimeSpan.FromHours(1))}");
        var own = ("X-Requested-With", "XMLHttpRequest");
        Task<Reply> Post(string form, params (string, string)[] headers) => server.SendAsync("POST", "web.test", "/account/rename", headers, Encoding.ASCII.GetBytes(form));
        async Task<JsonNode> Info() => JsonNode.Parse((await server.SendAsync("GET", "web.test", "/account/rename", [cookie])).Body)!;

        Assert.Equal(401, (await server.SendAsync("GET", "web.test", "/account/rename", [])).Status);
        Assert.Equal(401, (await Post("handle=Alpha", own)).Status);
        Assert.Equal(400, (await Post("handle=Alpha", cookie)).Status);  // not from our page
        Assert.Equal(400, (await Post("", cookie, own)).Status);
        Assert.Equal(400, (await Post("handle=Alpha&check=yes", cookie, own)).Status);

        var before = await Info();
        Assert.Equal(("second", 30, null, null, null), ((string?)before["handle"], (int)before["cooldownDays"]!, (long?)before["nextAt"], (string?)before["blocked"], (string?)before["formerly"]));

        var invalid = await Post("handle=x", cookie, own);
        Assert.Equal((400, "invalid"), (invalid.Status, (string)JsonNode.Parse(invalid.Body)!["status"]!));
        var taken = await Post("handle=NINTH&check=1", cookie, own);
        Assert.Equal((409, "taken"), (taken.Status, (string)JsonNode.Parse(taken.Body)!["status"]!));

        var checkedOnly = JsonNode.Parse((await Post("handle=Alpha&check=1", cookie, own)).Body)!;
        Assert.Equal(("ok", false, null), ((string)checkedOnly["status"]!, (bool)checkedOnly["applied"]!, (long?)checkedOnly["nextAt"]));
        Assert.Equal("second", state.Store.HandleOf(8));

        var done = JsonNode.Parse((await Post("handle=Alpha", cookie, own)).Body)!;
        Assert.Equal(("ok", true, T0 + 30 * Day), ((string)done["status"]!, (bool)done["applied"]!, (long)done["nextAt"]!));
        Assert.Equal("Alpha", state.Store.HandleOf(8));

        var again = await Post("handle=Beta", cookie, own);
        var refused = JsonNode.Parse(again.Body)!;
        Assert.Equal((409, "cooldown", T0 + 30 * Day), (again.Status, (string)refused["status"]!, (long)refused["until"]!));
        var after = await Info();
        Assert.Equal(("Alpha", T0 + 30 * Day, "second"), ((string?)after["handle"], (long)after["nextAt"]!, (string?)after["formerly"]));

        // the old handle is no profile, and another player cannot take it
        Assert.Equal(404, (await server.SendAsync("GET", "web.test", "/hunters/second", [viewer])).Status);
        var reserved = await Post("handle=second", viewer, own);
        Assert.Equal((409, "taken"), (reserved.Status, (string)JsonNode.Parse(reserved.Body)!["status"]!));
        now = T0 + 31 * Day;
        Assert.Null((string?)(await Info())["formerly"]);  // the period is over
    }
}
