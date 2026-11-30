using System.Diagnostics;
using Resurgence.Server;
using Sql = Resurgence.Server.Db;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The write lock's holders (#1159): a write transaction that holds it longer than half a second is logged with its caller, and the mission replies that only read do not take it.</summary>
[Collection("ProcessState")]  // the tests swap Db's log sink
public class LockHoldTests : MissionTestBase
{
    const string Deer = "{\"missions\": [{\"id\": 11, \"title\": \"Harvest a Test Deer\", \"dependencies\": [], \"rewards\": [{\"text\": \"10 gm$\"}], \"objectives\": [{\"id\": 0, \"title\": \"Harvest a Test Deer\"}]}]}";

    static List<string> Lines(Action act)
    {
        var (lines, old) = (new List<string>(), Sql.LogLongWrite);
        Sql.LogLongWrite = lines.Add;
        try { act(); }
        finally { Sql.LogLongWrite = old; }
        return lines;
    }

    [Fact]
    public void TestAWriteHeldOverHalfASecondIsLoggedWithItsCallerAndAShortOneIsNot()
    {
        state = New("long-write.db", Deer);
        var lines = Lines(() =>
        {
            using var con = state.Store.Open(ME);
            con.Begin();
            con.Commit();  // short
            con.BeginRead();
            Thread.Sleep(600);
            con.Commit();  // long, but a read: it holds no lock
            con.Begin();
            Thread.Sleep(600);
            con.Commit();  // long
        });
        var line = Assert.Single(lines);
        Assert.Matches(@"^write lock held [6-9]\d\d ms by LockHoldTests\.TestAWriteHeldOverHalfASecondIsLoggedWithItsCallerAndAShortOneIsNot$", line);
    }

    [Fact]
    public void TestALongWriteThatIsRolledBackOrNeverEndedIsLoggedToo()
    {
        state = New("long-write-ends.db", Deer);
        var lines = Lines(() =>
        {
            using var con = state.Store.Open(ME);
            con.Begin(true);
            Thread.Sleep(600);
            con.Rollback();
            using var dropped = state.Store.Open(ME);
            dropped.Begin();
            Thread.Sleep(600);  // disposed in its transaction
        });
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.EndsWith("by LockHoldTests.TestALongWriteThatIsRolledBackOrNeverEndedIsLoggedToo", l));
    }

    [Fact]
    public void TestTheMissionRepliesThatOnlyReadDoNotWaitForAWriter()
    {
        state = New("read-lock.db", Deer);
        state.MissionsReply(ME);  // the account's rows exist now: nothing to write
        using var writer = state.Store.Open(ME);
        writer.Begin();
        writer.Exec("INSERT INTO pending (account_id, body) VALUES ($a, '{}')");  // another request's transaction, open
        var timer = Stopwatch.StartNew();
        Assert.NotNull(state.MissionsReply(ME));  // with Begin() it waited for the 5 s busy timeout, then failed
        Assert.NotNull(state.WebMissions(ME));
        Assert.True(timer.Elapsed.TotalSeconds < 1.0);
        writer.Rollback();
    }

    [Fact]
    public void TestTheFirstMissionReplyOfAnAccountStillCreatesItsRows()
    {
        state = New("first-read.db", Deer);
        state.CreateAccount(9, "nine");
        Assert.NotNull(state.MissionsReply(9));
        using var con = state.Store.Open(9);
        Assert.Equal(1L, con.Scalar("SELECT COUNT(*) FROM mission_prefs WHERE account_id = $a"));
    }
}
