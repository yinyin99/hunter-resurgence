// The event campaign's count of each hunter (docs/server.md#per-player-aggregates), kept in the table `event_counts` by the aggregate mechanism (Aggregates.cs): the panel reads the standing from it and never recounts.
// The rule of what counts is State.CampaignCount (EventCampaign.cs), the one source of every row.
using System.Diagnostics;

namespace Resurgence.Server;

/// <summary>`event_counts` (#1141): one row per (account, event) with the number of the account's harvests that count for the campaign of that event, none for a count of 0. A banned account has no rows. The row is written by the one rule of
/// <see cref="State.CampaignCount"/>, through <see cref="Db.Campaign"/>: a store opened without a server state counts nothing. The rows of an event that is no longer the one that runs are left as they were.</summary>
sealed class EventCountsTable : IAggregate
{
    public static readonly EventCountsTable Instance = new();

    public string Table => "event_counts";

    public string Schema => """
        CREATE TABLE IF NOT EXISTS event_counts (
            account_id INTEGER NOT NULL, event TEXT NOT NULL, count INTEGER NOT NULL,
            PRIMARY KEY (account_id, event)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS event_counts_board ON event_counts (event, count DESC);
        """;

    public void OnHarvest(Db con, long kill)
    {
        if (con.Campaign is not { Event: { } e } campaign || campaign.Count(con, kill) == 0) return;
        con.Exec("INSERT INTO event_counts (account_id, event, count) VALUES (?, ?, 1) ON CONFLICT (account_id, event) DO UPDATE SET count = count + 1", con.Account, e);
    }

    public void Rebuild(Db con)
    {
        var account = con.Account!.Value;
        con.Exec("DELETE FROM event_counts WHERE account_id = ?", account);
        if (con.Campaign is not { Event: { } e } campaign || con.Scalar("SELECT banned FROM accounts WHERE id = ?", account) is not 0L) return;  // no campaign, or deleted or banned
        if (campaign.Count(con, null) is > 0 and var count)
            con.Exec("INSERT INTO event_counts (account_id, event, count) VALUES (?, ?, ?)", account, e, count);
    }
}

/// <summary>`admin campaign-check`: the campaign's standing from `event_counts` against the recount of every account's harvests it replaced.</summary>
public static class CampaignCheck
{
    /// <summary>Makes the standing <paramref name="runs"/> times each way and prints the median time of both, then the lines on which they differ (<see cref="State.CampaignLines"/>). 0: none differ (or no campaign: it says so, 1).</summary>
    public static int Run(State state, int runs, TextWriter output)
    {
        if (state.CampaignLines(false) is not { } stored)
        {
            output.WriteLine("the event of settings.json has no campaign: nothing to check");
            return 1;
        }
        long Median(Func<List<string>?> make)
        {
            var times = new List<long>();
            for (var i = 0; i < runs; i++)
            {
                var timer = Stopwatch.StartNew();
                make();
                times.Add(timer.ElapsedTicks * 1000000 / Stopwatch.Frequency);
            }
            return times.Order().ElementAt(times.Count / 2);
        }
        var table = Median(() => state.CampaignLines(false));
        var recount = Median(() => state.CampaignLines(true));
        var counted = state.CampaignLines(true)!;
        output.WriteLine($"standing recounted from every account's harvests (before event_counts): {recount / 1000.0:F1} ms (median of {runs})");
        output.WriteLine($"standing read from event_counts: {table / 1000.0:F2} ms (median of {runs})");
        var different = counted.Except(stored).Select(l => "only in the recount: " + l).Concat(stored.Except(counted).Select(l => "only in event_counts: " + l)).ToList();
        output.WriteLine($"{counted.Count} lines recounted, {stored.Count} from event_counts, {different.Count} differ");
        foreach (var line in different.Take(20))
            output.WriteLine(line);
        return different.Count == 0 ? 0 : 1;
    }
}
