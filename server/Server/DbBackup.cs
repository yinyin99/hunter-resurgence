using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Resurgence.Server;

public static class DbBackup
{
    // The databases of data_dir the server opens itself (Program.cs, Replay.cs: state.db); anything else there, like an
    // operator's safety copy, is not copied (#1125). The claims archive lives below data_dir and is not backed up (docs/deploy.md).
    public static readonly string[] Databases = ["state.db"];

    // A consistent copy of each of Databases (VACUUM INTO, not a file copy: ADR 0001) as <name>-<yyyyMMdd>.db in
    // <folder>; only the newest <keep> copies of each database stay. Safe while the server runs.
    public static void Run(string dataDir, string folder, int keep)
    {
        Directory.CreateDirectory(folder);
        var day = DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        foreach (var db in Databases.Select(d => Path.Combine(dataDir, d)).Where(File.Exists))
        {
            var name = Path.GetFileNameWithoutExtension(db);
            var copy = Path.Combine(folder, $"{name}-{day}.db");
            File.Delete(copy);
            using (var con = new SqliteConnection($"Data Source={db};Mode=ReadOnly;Pooling=False"))
            {
                con.Open();
                using var cmd = con.CreateCommand();
                cmd.CommandText = "VACUUM INTO $to";
                cmd.Parameters.AddWithValue("$to", copy);
                cmd.ExecuteNonQuery();
            }
            foreach (var old in Directory.GetFiles(folder, name + "-????????.db").OrderDescending().Skip(keep)) File.Delete(old);
            Console.WriteLine($"backup: {copy}");
        }
    }
}
