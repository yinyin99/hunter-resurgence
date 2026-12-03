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
    // new one, never half (#1308).
    public static void Run(string dataDir, string folder, int keep)
    {
        Directory.CreateDirectory(folder);
        var day = DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        foreach (var db in Databases.Select(d => Path.Combine(dataDir, d)).Where(File.Exists))
        {
            var name = Path.GetFileNameWithoutExtension(db);
            var copy = Path.Combine(folder, $"{name}-{day}.db");
            var part = copy + ".part";
            foreach (var stale in Directory.GetFiles(folder, name + "-????????.db.part*")) File.Delete(stale);  // what a killed run of any day left: the copy and the journal SQLite keeps beside it
            using (var con = new SqliteConnection($"Data Source={db};Mode=ReadOnly;Pooling=False"))
            {
                con.Open();
                using var cmd = con.CreateCommand();
                cmd.CommandText = "VACUUM INTO $to";
                cmd.Parameters.AddWithValue("$to", part);
                cmd.ExecuteNonQuery();
            }
            File.Move(part, copy, overwrite: true);
            foreach (var old in Directory.GetFiles(folder, name + "-????????.db").OrderDescending().Skip(keep)) File.Delete(old);
            Console.WriteLine($"backup: {copy}");
        }
    }
}
