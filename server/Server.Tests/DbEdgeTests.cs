using Resurgence.Server;

namespace Resurgence.Server.Tests;

/// <summary>The database wrapper and the schema steps on the edges: a view that shares a connection, a transaction ended by its own SQL, and a database from before the walked distance.</summary>
public class DbEdgeTests : IDisposable
{
    readonly string tmp = Directory.CreateTempSubdirectory("dbedge").FullName;

    public void Dispose() => Fixtures.DeleteDir(tmp);

    [Fact]
    public void DisposingASharedViewLeavesTheOwnersConnectionAndTransactionOpen()
    {
        var store = new Store(Path.Combine(tmp, "state.db"));
        using var owner = store.Open(7);
        owner.Begin();
        var view = owner.Sharing(8);
        view.Dispose();
        Assert.Equal(1L, owner.Scalar("SELECT 1"));
        owner.Exec("INSERT INTO accounts (id, steam_id64, handle, created_ts, account) VALUES (7, '76561190000000007', 'seven', 0, '{}')");
        owner.Commit();
        using var other = store.Open();
        Assert.Equal(1L, other.Scalar("SELECT COUNT(*) FROM accounts WHERE id = 7"));
    }

    [Fact]
    public void ATransactionThatItsOwnSqlEndedDoesNotStopTheDisposeOrKeepTheWriteLock()
    {
        var store = new Store(Path.Combine(tmp, "state.db"));
        var first = store.Open();
        first.Begin();
        first.Exec("COMMIT");  // the transaction is over; the wrapper still believes it is in one
        first.Dispose();
        using var second = store.Open();
        second.Begin();  // and the database takes a new writer
        second.Rollback();
    }

    [Fact]
    public void AnExpeditionTableFromBeforeTheWalkedDistanceGetsItsColumns()
    {
        var file = Path.Combine(tmp, "v30.db");
        using (var con = new Store(file).Open())
        {
            con.Exec("ALTER TABLE expeditions DROP COLUMN walked");
            con.Exec("ALTER TABLE expeditions DROP COLUMN last_x");
            con.Exec("ALTER TABLE expeditions DROP COLUMN last_z");
            con.Exec("PRAGMA user_version = 30");
        }
        using var check = new Store(file).Open();
        Assert.Equal(3L, check.Scalar("SELECT COUNT(*) FROM pragma_table_info('expeditions') WHERE name IN ('walked', 'last_x', 'last_z')"));
        Assert.Equal((long)Store.Version, check.Scalar("PRAGMA user_version"));
    }
}
