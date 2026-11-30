using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The start's check of the missions (<see cref="State.ConfirmMissions"/>) judges in read snapshots and holds the write lock only for what it writes, each mission in a transaction of its own (#1211), and finishes exactly what the old
/// pass, which judged an account in one BEGIN IMMEDIATE transaction, finished.</summary>
public class ConfirmMissionsLockTests : MissionTestBase
{
    // mission 11: an arrival, then a harvest, 10 gm$; mission 12 needs it (harvest of a fox, 20 gm$)
    static string Chain(string arrive) =>
        "{\"missions\": [{\"id\": 11, \"title\": \"Pond\", \"dependencies\": [], \"rewards\": [{\"text\": \"10 gm$\"}], \"objectives\": [{\"id\": 0, \"title\": \"" + arrive + "\"}, {\"id\": 1, \"title\": \"Then harvest a Test Deer\"}]},"
        + "{\"id\": 12, \"title\": \"Fox\", \"dependencies\": [11], \"rewards\": [{\"text\": \"20 gm$\"}], \"objectives\": [{\"id\": 0, \"title\": \"Harvest a Test Fox\"}]}]}";

    State Played(string file)
    {
        state = New(file, Chain("Zork at the Test Pond"));  // the first version read neither the arrival nor the order
        state.MissionCall(ME, "update_automatic_activation", System.Text.Encoding.ASCII.GetBytes("auto_mission_activate=true"));
        ActivateAll();
        Launch(2);
        Hb(Shot(1));  // a deer, before the place is entered
        Hb(Enter("TEST_RESERVE_TEST_POND"));
        Hb(Shot(2, species: 5));  // a fox: for the mission the first completion activates
        Assert.Equal("", Completed());
        return state;
    }

    [Fact]
    public void TestAnAccountWithNothingToFinishTakesNoWriteLock()
    {
        Played("confirm-lock.db");
        var later = New("confirm-lock.db", Chain("Zork at the Test Pond"), upkeep: false);  // the same titles: nothing new to finish
        using var other = later.Store.Open(ME);
        other.Begin();  // a player's write transaction, open for the whole start
        var timer = Stopwatch.StartNew();
        Assert.Equal(0, later.ConfirmMissions());  // judged in a read snapshot: it neither waits for that lock nor fails with "database is locked"
        Assert.True(timer.Elapsed.TotalSeconds < 2);
        other.Rollback();
    }

    [Fact]
    public void TestTheStartFinishesWhatTheOldPassFinishedAcrossRoundsAndPaysTheSame()
    {
        Played("confirm-new.db");
        var copyPath = state.Store.Backup();  // the same database for the old pass
        File.Move(copyPath, Path.Combine(tmp, "confirm-old.db"));
        var titles = Chain("Arrive at the Test Pond");  // this version reads the arrival: round 1 finishes it, round 2 the harvest older than it, and the completion activates the fox mission
        var fresh = New("confirm-new.db", titles, upkeep: false);
        var old = New("confirm-old.db", titles, upkeep: false);

        var finished = fresh.ConfirmMissions();
        var confirmOld = typeof(State).GetMethod("ConfirmAccount", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var oldFinished = 0;
        foreach (var account in old.Store.AccountIds())
        {
            using var con = old.Store.Open(account);
            con.Begin();
            oldFinished += (int)confirmOld.Invoke(old, [con, null, null, false, false, false])!;
            con.Commit();
        }

        Assert.Equal(3, finished);  // the arrival, the harvest, and the fox of the mission the completion activated
        Assert.Equal(oldFinished, finished);
        Assert.Equal(Completed(of: old), Completed(of: fresh));
        Assert.Equal("11,12", Completed(of: fresh));
        Assert.Equal((Gm(old), Reply(old.MissionsReply(ME)!).ToJsonString()), (Gm(fresh), Reply(fresh.MissionsReply(ME)!).ToJsonString()));
        Assert.Equal(Rows(old), Rows(fresh));  // missions, wallet, wallet log and toasts, row for row
        Assert.Equal(0, fresh.ConfirmMissions());  // and a second start finds nothing
    }

    static List<string> Rows(State of)
    {
        using var con = of.Store.Open(ME);
        List<string> rows = [];
        foreach (var (sql, columns) in new[]
                 {
                     ("SELECT mission_id, state, objectives, since, seen, kept, earlier, rules FROM missions WHERE account_id = $a ORDER BY mission_id", 8),
                     ("SELECT currency, amount FROM wallet WHERE account_id = $a ORDER BY currency", 2),
                     ("SELECT currency, amount, after, summary FROM wallet_log WHERE account_id = $a ORDER BY n", 4),
                     ("SELECT body FROM pending WHERE account_id = $a ORDER BY id", 1),
                 })
            rows.AddRange(con.Rows(sql).Select(r => string.Join("|", r.Take(columns).Select(c => Convert.ToString(c, System.Globalization.CultureInfo.InvariantCulture)))));
        return rows;
    }
}
