// The passes of the server's start that read every account (the hunterscore recount and the missions check) run again only when something they read changed, and after the server listens (#1308).
// A server update that changed none of it left the server without an answer for the 100 seconds or more they take, long enough for the game to give up the hunts.
using System.Security.Cryptography;
using System.Text;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>The recorded catalogue as text (<see cref="StartPasses.Stamp"/>).</summary>
    internal string CatalogueText() => application.ToJsonString();
}

public static class StartPasses
{
    /// <summary>Bump it in a pull request that changes how the passes judge: how a mission objective's title is read or how an event meets it (`MissionConditions.cs`, `MissionRules.cs`, `MissionOverrides.cs`, `MissionRollback.cs`,
    /// `Missions.cs`), the hunterscore (`Hunterscore.cs`, `HuntingStats.cs`) or what a statistic counts. What they read from files (the schema, `mission_rules.json`, `facts.json`, the catalogue) is in the stamp already;
    /// the code that judges is not, so without a bump the next start does not check again what the old code could not finish.</summary>
    public const int Version = 1;

    /// <summary>The file in the data folder that holds the stamp of the last start whose passes ran to the end. A database copy put back by hand (docs/deploy.md, "Backups") needs it deleted.</summary>
    public const string StampFile = "passes.stamp";

    static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    static string HashFile(string? file) => file is not null && File.Exists(file) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)))[..16] : "none";

    /// <summary>Everything the passes read that can change without a bump of <see cref="Version"/>: the schema, the operator's rules file, the facts file and the catalogue (the missions, the places, the species and the items the reader maps a title to).</summary>
    public static string Stamp(State state, string? rulesFile) =>
        $"{Store.Version}|{HashFile(rulesFile)}|{HashFile(Path.Combine(AppContext.BaseDirectory, "facts", "facts.json"))}|{Hash(state.CatalogueText())}|{Version}";

    /// <summary>Did the last start's passes run to the end with this stamp?</summary>
    public static bool Done(string dataDir, string stamp) =>
        Path.Combine(dataDir, StampFile) is var file && File.Exists(file) && File.ReadAllText(file) == stamp;

    /// <summary>The recount and the missions check, then the stamp: a start that stopped before the end leaves the old stamp, so the next one runs them again. Returns how many objectives the check finished.</summary>
    public static int Run(State state, string dataDir, string stamp)
    {
        var recount = System.Diagnostics.Stopwatch.StartNew();
        state.RecountHunterscores();
        Console.WriteLine($"start passes: hunterscores counted again ({recount.Elapsed.TotalSeconds:0.0} s)");
        var check = System.Diagnostics.Stopwatch.StartNew();
        var confirmed = state.ConfirmMissions();
        if (confirmed > 0)
            Console.WriteLine($"missions: {confirmed} objectives confirmed against the harvests and clues made before this start");
        Console.WriteLine($"start passes: missions checked ({check.Elapsed.TotalSeconds:0.0} s)");
        var file = Path.Combine(dataDir, StampFile);
        File.WriteAllText(file + ".new", stamp);
        File.Move(file + ".new", file, overwrite: true);
        return confirmed;
    }
}
