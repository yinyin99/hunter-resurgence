// `admin restore-stats` (#1511): the statistics of an archive claim made before the restore read the saved Public_user/getByHostname `stats` (docs/restore.md#storing-the-model).
using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Restore;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>The latest restore of the account that is not a merge, when it was an archive claim: its `restore_audit` row, the archived user id and the report; null for any other latest restore or none.</summary>
    static (long Id, string Uid, string Report)? LatestArchiveRestore(Db con) =>
        con.Rows("SELECT id, zip_sha256, report FROM restore_audit WHERE account_id = $a AND mode <> 'merge' ORDER BY id DESC LIMIT 1") is [var r] && ((string)r[1]).StartsWith("archive:", StringComparison.Ordinal)
            ? ((long)r[0], ((string)r[1])["archive:".Length..], (string)r[2]) : null;

    /// <summary>`admin restore-stats` (#1511): the statistics row of an account whose archive claim found no `Statistics/total` (its latest restore, not a merge, reported `statistics (not in the zip)`) and that has no statistics row, written from
    /// the `stats` of the `Public_user/getByHostname` reply its restore kept (read as a restore reads it, <see cref="Importer.FromReplies"/>). The account is not restored again: its skills, wallet and play stay. One JSON line per account
    /// {account, hunterscoreBefore, hunterscoreAfter, achievementsChanged, thresholdsEarned} (the hunterscore switches from the archived ranks base to the statistics, `achievementsChanged` counts the achievement rows that are made or whose counter rises, `thresholdsEarned` the thresholds that get an earn time), then one total line {accounts, skipped, pending, applied}: `skipped` counts the accounts that qualify but whose kept reply holds no usable `stats` (a profile-only archived player), listed in no line of their own. An account with a hunt the server has not counted yet (open, or closed with no statistics stored: <see cref="Unstored"/>) is neither written nor previewed, because its score and thresholds would differ from what apply writes: it gets an {account, pending} line and counts in `pending` (start the server once, which counts the hunt, then run again). With `apply` each account is one transaction that also counts the hunterscore and the achievements as a restore does; a second run
    /// lists nothing (the row exists). Without `apply` nothing is written and no write lock is taken (#1199).</summary>
    public IEnumerable<string> RestoreStatistics(bool apply, long? only = null)
    {
        const string Missing = "statistics (not in the zip)", FromProfile = "statistics (from Public_user/getByHostname)";
        long accounts = 0, skipped = 0, pending = 0;
        foreach (var account in (only is { } one ? [one] : Store.AccountIds()).Order())
        {
            using var con = Con(account);
            con.Begin(apply);
            if (con.Scalar("SELECT 1 FROM statistics WHERE account_id = $a") is not null || LatestArchiveRestore(con) is not { } last || !last.Report.Contains(Missing, StringComparison.Ordinal))
                continue;
            StatsBlock? block = null;
            if (con.Rows("SELECT path, body FROM extras WHERE account_id = $a AND path LIKE 'Public!_user!_getByHostname%' ESCAPE '!' ORDER BY path LIMIT 1") is [var saved])
            {
                try
                {
                    var read = Importer.FromReplies(last.Uid, "", [new((string)saved[0], "/v1/Public_user/getByHostname", new Dictionary<string, string>(), 200, Encoding.UTF8.GetBytes((string)saved[1]))], Catalogue);
                    block = read.Report.Restored.Contains(FromProfile) ? read.Model.Stats : null;
                }
                catch (RestoreException) { }  // a reply that names another id than the archived profile's: not read
            }
            if (block is null)  // a profile-only player: the archive saved no profile reply with statistics, so there is nothing to restore
            {
                skipped++;
                continue;
            }
            if (con.Scalar($"SELECT 1 FROM expeditions WHERE account_id = $a AND {Unstored} LIMIT 1") is not null)
            {
                pending++;
                yield return new JsonObject { ["account"] = account, ["pending"] = "a hunt is open or not counted yet: start the server once so it counts it, then run this again" }.ToJsonString(LineJson);
                continue;
            }
            var before = ScoreOf(con, account);
            var total = (JsonObject)RestoredReads.StatisticsTotal(con, true, block);  // no hunt is open or uncounted here (pending, above): with and without the open hunt are the same
            var after = Score(facts, (JsonObject)total["data"]!);
            var plan = AchievementPlan(con, total, (long)Clock());
            if (apply)
            {
                PlayerRows.SetStatistics(con, block.UserStats, block.Distance, block.Duration, null, null);
                HunterscoreIn(con, account, true, before);  // as the restore counts it: the referral entry does not "gain" the jump
                con.Commit();
            }
            accounts++;
            yield return new JsonObject
            {
                ["account"] = account, ["hunterscoreBefore"] = before, ["hunterscoreAfter"] = after,
                ["achievementsChanged"] = plan.Count(p => p.Changed), ["thresholdsEarned"] = plan.Sum(p => p.Earned),
            }.ToJsonString(LineJson);
        }
        yield return new JsonObject { ["accounts"] = accounts, ["skipped"] = skipped, ["pending"] = pending, ["applied"] = apply }.ToJsonString(LineJson);
    }
}
