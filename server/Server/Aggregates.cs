// Per-player aggregates (docs/server.md#per-player-aggregates): rows kept for each account in a table of their own, so that a board or a count is a query and not a scan of every player's data.
// One mechanism for all of them: a harvest updates them in its own transaction, whatever changes whether a harvest counts rebuilds the account's rows, and the schema step fills them once.
namespace Resurgence.Server;

/// <summary>One per-player aggregate. The table is keyed by `account_id` but is not in <see cref="Store.PlayerTables"/> (its readers span accounts), so its SQL names the account itself and `$a` is not used on it.
/// A new aggregate is a class that implements this and a line in <see cref="Aggregates.All"/>: no hook point changes.</summary>
public interface IAggregate
{
    /// <summary>The table; the schema step runs <see cref="Schema"/> and fills the aggregate when it does not exist yet.</summary>
    string Table { get; }

    /// <summary>`CREATE TABLE` and `CREATE INDEX` statements, each with IF NOT EXISTS.</summary>
    string Schema { get; }

    /// <summary>A harvest was stored as <paramref name="kill"/> of the account of <paramref name="con"/>, in the harvest's transaction: update the rows it changes. Cheaper than <see cref="Rebuild"/>, and equal to it.</summary>
    void OnHarvest(Db con, long kill);

    /// <summary>Write the account's rows again from its data, in the caller's transaction, replacing what it had: the one way to put right whatever changed whether a harvest counts. The account is that of <paramref name="con"/>;
    /// one that does not exist (deleted) or is banned has no rows.</summary>
    void Rebuild(Db con);
}

/// <summary>The aggregates, and the entry every hook point calls (never an aggregate directly), in the caller's transaction.</summary>
public static class Aggregates
{
    public static readonly IReadOnlyList<IAggregate> All = [BestsTable.Instance];

    /// <summary>A harvest was stored: <see cref="State.StoreHarvest"/>, for the account that holds it (a harvest credited to the member who shot the animal is stored for him).</summary>
    public static void OnHarvest(Db con, long kill)
    {
        foreach (var aggregate in All)
            aggregate.OnHarvest(con, kill);
    }

    /// <summary>Whatever changes whether a harvest counts for <paramref name="account"/> (a rescore, a disqualification, hiding a harvest, a harvest moved to its shooter, a restore, a claim, a ban or its lifting, deleting the account):
    /// its rows of every aggregate are made again. <paramref name="con"/> may be any connection in the transaction, of this account or not.</summary>
    public static void Rebuild(Db con, long account)
    {
        var mine = con.Sharing(account);
        foreach (var aggregate in All)
            aggregate.Rebuild(mine);
    }

    /// <summary>The schema step (every start, guarded by the tables): an aggregate whose table does not exist is created and filled for every account, from the data its rebuild reads. Once; the harvests after it keep it right.</summary>
    public static void Migrate(Db con)
    {
        foreach (var aggregate in All)
        {
            if ((long)con.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = ?", aggregate.Table)! > 0) continue;
            con.Script(aggregate.Schema);
            foreach (var id in con.Rows("SELECT id FROM accounts ORDER BY id").Select(r => (long)r[0]).ToList())
                aggregate.Rebuild(con.Sharing(id));
        }
    }
}
