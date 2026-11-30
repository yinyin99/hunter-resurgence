using System.Diagnostics;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>An admin command run beside the live server must not hold the database's write lock (#1199): a dry run reads in a deferred transaction, and the command opens the store without the start's writing passes.</summary>
public class AdminDryRunLockTests : MissionTestBase
{
    static string Missions(string reserves) =>
        "{\"missions\": [{\"id\": 11, \"title\": \"Harvest a Test Deer\", \"dependencies\": [], \"rewards\": [{\"text\": \"10 gm$\"}]" + reserves + ", \"objectives\": [{\"id\": 0, \"title\": \"Harvest a Test Deer\"}]}]}";

    /// <summary>One write by another connection, as a player's heartbeat makes it; the seconds it waited for the lock (the connection waits up to 5 before it fails).</summary>
    static double Write(State of)
    {
        var timer = Stopwatch.StartNew();
        using var con = of.Store.Open(ME);
        con.Begin();
        con.Exec("INSERT INTO pending (account_id, body) VALUES ($a, '{}')");
        con.Commit();
        return timer.Elapsed.TotalSeconds;
    }

    [Fact]
    public void TestADryRunRollbackLeavesTheWriteLockToOtherConnections()
    {
        state = New("dry-lock.db", Missions(""));
        ActivateAll();
        Launch(3);
        Hb(Shot(1));  // finished in reserve 3
        var strict = New("dry-lock.db", Missions(", \"reserves\": [2]"), upkeep: false);  // the mission now lists reserve 2: the rollback would reopen it
        using var lines = strict.RollbackMissions(apply: false).GetEnumerator();
        Assert.True(lines.MoveNext());
        Assert.Contains("mission 11 (completed, active again) objectives 0", lines.Current);  // the dry run is inside its account's transaction here
        Assert.True(Write(strict) < 1.0);  // another connection writes at once: no wait for a lock, no "database is locked"
        Assert.True(lines.MoveNext());
        Assert.StartsWith("would reopen 1 objectives in 1 missions", lines.Current);
        Assert.Equal("11", Completed(of: strict));  // a dry run: the mission is still completed
    }

    [Fact]
    public void TestOpeningTheStoreForACommandWritesNothingAndTheServersStartDoes()
    {
        state = New("admin-open.db", Missions(""));
        state.Store.AddToken("expired", ME, TimeSpan.FromSeconds(-60));
        using var watcher = state.Store.Open();
        long Version() => (long)watcher.Scalar("PRAGMA data_version")!;  // changes when another connection commits a change
        long Expired() => (long)watcher.Scalar("SELECT COUNT(*) FROM tokens WHERE expires_ts <= ?", (long)Py.Now())!;
        var before = Version();
        Assert.Equal(1, Expired());

        New("admin-open.db", Missions(""), upkeep: false);  // an admin command's state
        Assert.Equal((before, 1), (Version(), Expired()));  // not a row written, not a row purged

        New("admin-open.db", Missions(""));  // the server's start
        Assert.Equal(0, Expired());
    }
}
