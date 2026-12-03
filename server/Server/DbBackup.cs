using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Resurgence.Server;

public static class DbBackup
{
    // The databases of data_dir the server opens itself (Program.cs, Replay.cs: state.db); anything else there, like an
    // operator's safety copy or the claims archive (archive_db), is not copied (#1125, docs/deploy.md).
    internal static readonly string[] Databases = ["state.db"];

    // A consistent copy of each of Databases (VACUUM INTO, not a file copy: ADR 0001) as <name>-<yyyyMMdd>.db in
    // <folder>; only the newest <keep> copies of each database stay. Safe while the server runs, and safe to kill (a container
    // stop): the copy is made as <copy>.part and renamed over the finished one, so a day's copy is the whole old one or the whole
    // new one, never half (#1308). Only <name>-<8 digits>.db counts for <keep>: an operator's copy in the folder is never
    // deleted (#1316). One run at a time per folder (a lock file): a second one fails instead of renaming a half-written
    // copy; a run that fails removes its own .part.
    public static void Run(string dataDir, string folder, int keep)
    {
        Directory.CreateDirectory(folder);
        using var _ = new FileStream(Path.Combine(folder, "backup.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        var day = DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        foreach (var db in Databases.Select(d => Path.Combine(dataDir, d)).Where(File.Exists))
        {
            var name = Path.GetFileNameWithoutExtension(db);
            var copy = Path.Combine(folder, $"{name}-{day}.db");
            var part = copy + ".part";
            foreach (var stale in Directory.GetFiles(folder, name + "-????????.db.part*")) File.Delete(stale);  // what a killed run of any day left: the copy and the journal SQLite keeps beside it
            try
            {
                using (var con = new SqliteConnection($"Data Source={db};Mode=ReadOnly;Pooling=False"))
                {
                    con.Open();
                    using var cmd = con.CreateCommand();
                    cmd.CommandText = "VACUUM INTO $to";
                    cmd.Parameters.AddWithValue("$to", part);
                    cmd.ExecuteNonQuery();
                }
                File.Move(part, copy, overwrite: true);
            }
            catch
            {
                foreach (var left in Directory.GetFiles(folder, Path.GetFileName(part) + "*")) File.Delete(left);  // a full disk: not left until the next run
                throw;
            }
            // GetFiles' ? also matches no character (state-1.db), so the tag is checked here
            foreach (var old in Directory.GetFiles(folder, name + "-????????.db").Where(f => Path.GetFileNameWithoutExtension(f)[(name.Length + 1)..] is { Length: 8 } tag && tag.All(char.IsAsciiDigit)).OrderDescending().Skip(keep)) File.Delete(old);
            Console.WriteLine($"backup: {copy}");
        }
    }
}
