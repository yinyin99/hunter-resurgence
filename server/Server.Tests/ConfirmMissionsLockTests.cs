using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The start's check of the missions (<see cref="State.ConfirmMissions"/>) judges in read snapshots and holds the write lock only for what it writes, each mission in a transaction of its own (#1219): it finishes what the
/// old pass, which judged an account in one BEGIN IMMEDIATE transaction, finished, and never writes from a result a concurrent writer made stale.</summary>
public class ConfirmMissionsLockTests : MissionTestBase
{
    // mission 11: an arrival, then a harvest (and, with `third`, a harvest nobody made), 10 gm$; mission 12 needs it (harvest of a fox, 20 gm$)
    static string Chain(string arrive, bool third = false) =>
        "{\"missions\": [{\"id\": 11, \"title\": \"Pond\", \"dependencies\": [], \"rewards\": [{\"text\": \"10 gm$\"}], \"objectives\": [{\"id\": 0, \"title\": \"" + arrive + "\"}, {\"id\": 1, \"title\": \"Then harvest a Test Deer\"}"
        + (third ? ", {\"id\": 2, \"title\": \"Harvest a Plains Elk\"}" : "") + "]},"
        + "{\"id\": 12, \"title\": \"Fox\", \"dependencies\": [11], \"rewards\": [{\"text\": \"20 gm$\"}], \"objectives\": [{\"id\": 0, \"title\": \"Harvest a Test Fox\"}]}]}";

    State Played(string file, bool auto = true, bool third = false, double? at = null)
    {
        state = New(file, Chain("Zork at the Test Pond", third));  // the first version read neither the arrival nor the order
        if (at is { } t)
            state.Clock = () => t;
        if (auto)
            state.MissionCall(ME, "update_automatic_activation", System.Text.Encoding.ASCII.GetBytes("auto_mission_activate=true"));
        ActivateAll();
        Launch(2);
        Hb(Shot(1));  // a deer, before the place is entered
        Hb(Enter("TEST_RESERVE_TEST_POND"));
        Hb(Shot(2, species: 5));  // a fox: for the mission the first completion activates
        Assert.Equal("", Completed());
        return state;
    }

    static long Count(State of, string sql, params object?[] args)
    {
        using var con = of.Store.Open(ME);
        return Convert.ToInt64(con.Scalar(sql, args));
    }

    static string Row(State of, long mission)
    {
        using var con = of.Store.Open(ME);
        return string.Join("|", con.Rows("SELECT state, objectives FROM missions WHERE account_id = $a AND mission_id = ?", mission)[0]);
    }

    [Fact]
    public void TestAnAccountWithNothingToFinishTakesNoWriteLock()
    {
        Played("confirm-lock.db");
        var later = New("confirm-lock.db", Chain("Zork at the Test Pond"), upkeep: false);  // the same titles: nothing new to finish
        using var other = later.Store.Open(ME);
        other.Begin();  // a player's write transaction, open for the whole start
        Assert.Equal(0, later.ConfirmMissions());  // judged in a read snapshot: it neither waits for that lock nor fails with "database is locked"
        other.Rollback();
    }

    [Fact]
    public void TestTheStartFinishesAcrossRoundsWhatTheOldPassFinishedAndPaysOnce()
    {
        Played("confirm-rounds.db");
        var gm = Gm();
        var later = New("confirm-rounds.db", Chain("Arrive at the Test Pond"), upkeep: false);  // this version reads the arrival: round 1 finishes it, round 2 the harvest older than it, and the completion activates the fox mission

        var finished = later.ConfirmMissions();

        Assert.Equal(3, finished);  // the arrival, the harvest, and the fox of the mission the completion activated
        Assert.Equal("11,12", Completed(of: later));
        Assert.Equal(gm + 30, Gm(later));
        using (var con = later.Store.Open(ME))
            Assert.Equal(new[] { "10", "20" }, con.Rows("SELECT amount FROM wallet_log WHERE account_id = $a AND summary = 'gm$ reward' ORDER BY n").Select(r => Convert.ToString(Convert.ToInt64(r[0]))).ToArray());
        Assert.Equal(1, Count(later, "SELECT COUNT(*) FROM pending WHERE account_id = $a AND body LIKE '%Mission Pond completed.%'"));
        Assert.Equal(1, Count(later, "SELECT COUNT(*) FROM pending WHERE account_id = $a AND body LIKE '%Mission Fox completed.%'"));
        Assert.Equal(0, later.ConfirmMissions());  // and a second start finds nothing
    }

    /// <summary>The start confirms what the harvests of `harvested` finished, at the time `started`, with a mission reward bonus of x2 from `from` until `until`; the payments of the two missions.</summary>
    State Waiting(string file, double harvested, double started, double from, double until, bool forgetTimes = false)
    {
        Played(file, at: harvested);
        if (forgetTimes)
            using (var con = state.Store.Open(ME))
                con.Exec("UPDATE events SET ts = NULL WHERE account_id = $a");  // events from before the server kept their time
        var later = New(file, Chain("Arrive at the Test Pond"), upkeep: false);
        later.Clock = () => started;
        later.SetMissionBonuses([new(2, from, until)]);
        return later;
    }

    [Fact]
    public void TestTheDryRunOfTheStartReportsWhatTheStartPaysUnderTheBonusOfEachHarvest()
    {
        var t = MissionBonusTests.T0;
        var later = Waiting("dry.db", t, t + 7200, t - 60, t + 60);
        var lines = later.RecheckMissions().ToList();
        Assert.Contains("completes (pays 20 gm$, 0 em$)", lines[0]);
        Assert.Contains("completes (pays 40 gm$, 0 em$)", lines[0]);
        Assert.Contains("pay 60 gm$ and 0 em$", lines[^1]);
    }

    List<(double Amount, double? Base, string? Event)> ConfirmedUnder(string file, double harvested, double started, double from, double until, bool forgetTimes = false)
    {
        var later = Waiting(file, harvested, started, from, until, forgetTimes);
        Assert.Equal(3, later.ConfirmMissions());
        Assert.Equal("11,12", Completed(of: later));
        return MissionBonusTests.Paid(later, ME, "gm$ reward");
    }

    [Fact]
    public void TestAMissionConfirmedAfterTheWindowIsPaidTwiceWhenItsHarvestWasMadeInIt()
    {
        var t = MissionBonusTests.T0;
        Assert.Equal([(20.0, (double?)10, "mission_bonus"), (40.0, (double?)20, "mission_bonus")], ConfirmedUnder("late.db", t, t + 7200, t - 60, t + 60));
    }

    [Fact]
    public void TestAMissionConfirmedInsideTheWindowIsPaidOnceWhenItsHarvestWasMadeBeforeIt()
    {
        var t = MissionBonusTests.T0;
        Assert.Equal([(10.0, (double?)10, (string?)null), (20.0, (double?)20, null)], ConfirmedUnder("early.db", t, t + 30, t + 10, t + 3600));
    }

    [Fact]
    public void TestAMissionFinishedByAnEventWithNoRecordedTimeIsNeverPaidTwice()
    {
        var t = MissionBonusTests.T0;
        Assert.Equal([(10.0, (double?)10, (string?)null), (20.0, (double?)20, null)], ConfirmedUnder("untimed.db", t, t + 30, t - 60, t + 3600, forgetTimes: true));
    }

    /// <summary>The start's passes against the old single-transaction pass on a copy of the same database: every row they write, the toasts and the payments included.</summary>
    void SameAsTheOldPass(string file, bool auto, bool third)
    {
        Played(file, auto, third);
        var copy = state.Store.Backup();
        File.Move(copy, Path.Combine(tmp, "old-" + file));
        var titles = Chain("Arrive at the Test Pond", third);
        var fresh = New(file, titles, upkeep: false);
        var old = New("old-" + file, titles, upkeep: false);

        var finished = fresh.ConfirmMissions();
        var oldFinished = 0;
        foreach (var account in old.Store.AccountIds())
        {
            using var con = old.Store.Open(account);
            con.Begin();
            oldFinished += old.ConfirmAccount(con);
            con.Commit();
        }

        Assert.True(finished > 0);
        Assert.Equal(oldFinished, finished);
        Assert.Equal(Rows(old), Rows(fresh));
        Assert.Equal(0, fresh.ConfirmMissions());  // and a second start finds nothing
    }

    [Fact]
    public void TestTheStartWritesTheRowsTheOldPassWroteWhenMissionsCompleteAndActivateOthers() => SameAsTheOldPass("same-complete.db", auto: true, third: false);

    [Fact]
    public void TestTheStartWritesTheRowsTheOldPassWroteWhenAMissionStaysActiveWithObjectiveToasts() => SameAsTheOldPass("same-active.db", auto: false, third: true);

    /// <summary>Every column of the missions rows (`since`, `seen`, `kept`, `earlier`, `rules` too), the wallet, its log without the times, and the toasts in order.</summary>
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
            rows.AddRange(con.Rows(sql).Select(row => string.Join("|", row.Take(columns).Select(c => Convert.ToString(c, System.Globalization.CultureInfo.InvariantCulture)))));
        return rows;
    }

    [Fact]
    public void TestAMissionAnotherWriterCompletedBetweenTwoWritesIsNotPaidOrToastedTwice()
    {
        // mission 13 is a harvest the first version did not read; mission 11 is written first (its arrival), then 13
        state = New("confirm-done.db", Chain("Zork at the Test Pond").Replace("\"missions\": [", "\"missions\": [{\"id\": 13, \"title\": \"Deer\", \"dependencies\": [], \"rewards\": [{\"text\": \"5 gm$\"}], \"objectives\": [{\"id\": 0, \"title\": \"Zork a Test Deer\"}]},"));
        ActivateAll();
        Launch(2);
        Hb(Shot(1));
        Hb(Enter("TEST_RESERVE_TEST_POND"));
        var later = New("confirm-done.db", Chain("Arrive at the Test Pond").Replace("\"missions\": [", "\"missions\": [{\"id\": 13, \"title\": \"Deer\", \"dependencies\": [], \"rewards\": [{\"text\": \"5 gm$\"}], \"objectives\": [{\"id\": 0, \"title\": \"Harvest a Test Deer\"}]},"), upkeep: false);
        var gm = Gm(later);
        var once = 0;
        later.AfterConfirmWrite = written =>
        {
            if (once++ > 0)
                return;
            // after mission 11 was written, an operator's or a player's write completes and pays mission 13: its result, judged before, is stale
            using (var con = later.Store.Open(ME))
            {
                con.Begin();
                con.Exec("UPDATE missions SET state = 3, objectives = '[]' WHERE account_id = $a AND mission_id = 13");
                con.Exec("INSERT INTO pending (account_id, body) VALUES ($a, ?)", "{\"text\": \"Mission Deer completed.\"}");
                con.Commit();
            }
            later.Give(ME, "gm", 5);
        };

        Assert.Equal(2, later.ConfirmMissions());  // mission 11: the arrival, then the harvest; mission 13 is not written from the stale result

        Assert.Equal("3|[]", Row(later, 13));
        Assert.Equal(gm + 5 + 10, Gm(later));  // the other writer's 5 once, our mission 11's 10 once
        Assert.Equal(1, Count(later, "SELECT COUNT(*) FROM pending WHERE account_id = $a AND body LIKE '%Mission Deer completed.%'"));
        Assert.Equal(1, Count(later, "SELECT COUNT(*) FROM pending WHERE account_id = $a AND (body LIKE '%objective%Arrive at the Test Pond%completed%' OR body LIKE '%objective%Harvest a Test Deer%completed%')"));  // the arrival's toast of mission 11; none for the harvest of mission 13
    }

    [Fact]
    public void TestObjectivesAnotherWriterAddedBetweenJudgingAndWritingAreKeptAndTheMissionIsJudgedAgain()
    {
        Played("confirm-added.db", auto: false, third: true);
        var later = New("confirm-added.db", Chain("Arrive at the Test Pond", third: true), upkeep: false);
        var gm = Gm(later);
        var once = 0;
        later.AfterConfirmJudged = _ =>
        {
            if (once++ > 0)
                return;
            using var con = later.Store.Open(ME);  // the arrival finished by someone else, after the read pass judged both the arrival and the harvest open
            con.Begin();
            con.Exec("UPDATE missions SET objectives = '[0]' WHERE account_id = $a AND mission_id = 11");
            con.Commit();
        };

        Assert.Equal(1, later.ConfirmMissions());  // the harvest, judged again against the row as it is: the arrival is not finished or toasted a second time

        Assert.Equal("2|[0, 1]", Row(later, 11));  // the other writer's objective is kept, ours is added
        Assert.Equal(gm, Gm(later));  // the mission is not complete: no payment
        Assert.Equal(1, Count(later, "SELECT COUNT(*) FROM pending WHERE account_id = $a AND body LIKE '%objective%completed%'"));
    }

    // a single-hunt mission with two objectives: a deer (the first version cannot read "Zork"), then a fox nobody makes, so the mission stays active when the deer is finished
    static string OneHunt(string deer) =>
        "{\"missions\": [{\"id\": 21, \"title\": \"One hunt\", \"singleExpedition\": true, \"dependencies\": [], \"rewards\": [{\"text\": \"5 gm$\"}], \"objectives\": [{\"id\": 0, \"title\": \"" + deer + "\"}, {\"id\": 1, \"title\": \"Harvest a Test Fox\"}]}]}";

    /// <summary>The start's passes run while the server listens (#1308): a hunt a player starts between the judging and the writing must not let the hunt before it finish a single-hunt objective.</summary>
    [Theory]
    [InlineData(false, 1, "2|[0]")]
    [InlineData(true, 0, "2|[]")]
    public void TestAHuntStartedBetweenJudgingAndWritingFinishesNothingOnTheHuntBefore(bool newHuntMeanwhile, int finished, string row)
    {
        var file = newHuntMeanwhile ? "one-hunt-new.db" : "one-hunt-same.db";
        state = New(file, OneHunt("Zork a Test Deer"));
        ActivateAll();
        Launch(2);
        Hb(Shot(1));  // the deer of this hunt
        var later = New(file, OneHunt("Harvest a Test Deer"), upkeep: false);
        if (newHuntMeanwhile)
            later.AfterConfirmJudged = _ =>
            {
                Launch(2);  // a player launches a new hunt after the read pass judged the first one's deer met
                Hb(Spot(9));
                later.AfterConfirmJudged = null;
            };

        Assert.Equal(finished, later.ConfirmMissions());

        Assert.Equal(row, Row(later, 21));
    }

    /// <summary>A start whose check throws (a failing disk, a bug) leaves the old marker: the next start runs the passes again, however far this one got.</summary>
    [Fact]
    public void TestTheStampIsNotWrittenWhenAPassThrows()
    {
        state = New("one-hunt-throws.db", OneHunt("Zork a Test Deer"));
        ActivateAll();
        Launch(2);
        Hb(Shot(1));
        var later = New("one-hunt-throws.db", OneHunt("Harvest a Test Deer"), upkeep: false);
        later.AfterConfirmJudged = _ => throw new IOException("disk");  // the account has an objective to finish, so the write pass is reached

        Assert.Throws<IOException>(() => StartPasses.Run(later, tmp, "stamp"));

        Assert.False(StartPasses.Done(tmp, "stamp"));
        Assert.False(File.Exists(Path.Combine(tmp, StartPasses.StampFile)));
        later.AfterConfirmJudged = null;
        StartPasses.Run(later, tmp, "stamp");  // the next start finishes the objective and then writes it
        Assert.True(StartPasses.Done(tmp, "stamp"));
        Assert.Equal("2|[0]", Row(later, 21));
    }
}
