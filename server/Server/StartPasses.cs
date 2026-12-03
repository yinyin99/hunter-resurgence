// The passes of the server's start that read every account (the hunterscore recount and the missions check) run only when something they read changed, and after the server listens (#1308).
// A server update that changed none of it left the server without an answer for the 100 seconds or more they take, long enough for the game to give up the hunts.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>The recorded catalogue and the achievement definitions of the connect reply as text (<see cref="StartPasses.Stamp"/>).</summary>
    internal string CatalogueText() => application.ToJsonString() + (connect["achievements"]?.ToJsonString() ?? "");
}

public static class StartPasses
{
    /// <summary>Bump it in a pull request that changes any of these (the one list; the same in AGENTS.md and docs/server.md, "The start passes"): how an event meets a mission objective (`MissionConditions.cs`, `MissionRollback.cs`,
    /// `Missions.cs`), the weapon families (`WeaponFamilies.cs`), the ammunition rule (`State.Ethical`, `AmmoCheck`), the hunterscore and the achievements it awards (`Hunterscore.cs`, `HuntingStats.cs`).
    /// The stamp already holds the schema, `mission_rules.json`, `facts.json`, the catalogue, the achievement definitions, two settings and how every objective is read (`coverage --rules`): none of those needs a bump.</summary>
    public const int Version = 1;

    /// <summary>The file in the data folder that holds the stamp of the last start whose passes ran to the end. A database copy put back by hand (docs/deploy.md, "Backups") needs it deleted.</summary>
    public const string StampFile = "passes.stamp";

    static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    static string HashFile(string? file) => file is not null && File.Exists(file) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)))[..16] : "none";

    /// <summary>The settings that change what the passes judge: named animals placed (a harvest meets a named animal's objective by its place), and whether the server is a community one.</summary>
    public static string Settings(JsonObject cfg) => $"{(bool?)cfg["spawn_named_animals"] ?? false}|{(bool?)cfg["offline_mode"] ?? true}";

    /// <summary>Everything the passes read that can change without a bump of <see cref="Version"/>: the schema, the operator's rules file, the facts file, the catalogue and the achievement definitions, the settings, and how
    /// every objective of the catalogue is read in words (the `coverage --rules` report: the reader, the weapons an objective accepts, the overrides). It takes a second or two: call it after the server listens.</summary>
    public static string Stamp(State state, string? rulesFile, string settings) =>
        $"{Store.Version}|{HashFile(rulesFile)}|{HashFile(Path.Combine(AppContext.BaseDirectory, "facts", "facts.json"))}|{Hash(state.CatalogueText())}|{Hash(string.Join('\n', state.MissionCoverage(rules: true)))}|{Hash(settings)}|{Version}";

    /// <summary>Did the last start's passes run to the end with this stamp?</summary>
    public static bool Done(string dataDir, string stamp) =>
        Path.Combine(dataDir, StampFile) is var file && File.Exists(file) && File.ReadAllText(file) == stamp;

    /// <summary>The start's decision and the passes (`cfg`: the settings): skipped when the stamp is the one the last complete run left, else <see cref="Run"/>. Returns whether they ran.</summary>
    public static bool RunIfChanged(State state, string dataDir, JsonObject cfg)
    {
        var stamp = Stamp(state, cfg["recordings_dir"] is JsonValue dir ? Path.Combine((string)dir!, State.MissionRulesFile) : null, Settings(cfg));
        if (Done(dataDir, stamp))
        {
            Console.WriteLine("start passes: nothing they read changed since the last start, skipped");
            return false;
        }
        Console.WriteLine("start passes: something they read changed: the hunterscore recount and the missions check run now, the server answers meanwhile");
        Run(state, dataDir, stamp);
        return true;
    }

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
