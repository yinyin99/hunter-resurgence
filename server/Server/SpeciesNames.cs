// The species' names in every language the game ships (#1564): the locale scripts the server serves carry `hun_species_<define>` and `animal_name_<define>` for each species, so a trophy shot's file, named in the player's own
// language, can be matched to a kill by the species and not by its English name. The scripts are the mirror's (`mirror_dir`, game text: not in the repository); no mirror, or no script, means no names: only English files match then.
namespace Resurgence.Server;

public sealed class SpeciesNames
{
    public static readonly SpeciesNames None = new([]);

    readonly Dictionary<string, HashSet<string>> byName = [];
    readonly HashSet<string> defines = [];

    /// <summary>`names` are (species define, name in some language); the names are compared as <see cref="State.ShotKey"/> reads them, the defines in lower case.</summary>
    public SpeciesNames(IEnumerable<(string Define, string Name)> names)
    {
        foreach (var (define, name) in names)
        {
            var lower = define.ToLowerInvariant();
            defines.Add(lower);
            if (State.ShotKey(name) is { Length: > 0 } key)
                (byName.TryGetValue(key, out var set) ? set : byName[key] = []).Add(lower);
        }
    }

    /// <summary>Whether the scripts have a species with this define (lower case).</summary>
    public bool Has(string define) => defines.Contains(define);

    /// <summary>The species (defines, lower case) a name (as <see cref="State.ShotKey"/> reads it) is in some language.</summary>
    public IEnumerable<string> Defines(string key) => byName.TryGetValue(key, out var set) ? set : [];

    /// <summary>The species of a name; null when it names none, or more than one (another language's word for another animal).</summary>
    public string? Define(string key) => byName.TryGetValue(key, out var set) && set.Count == 1 ? set.First() : null;

    /// <summary>The names of every locale script under `&lt;mirror&gt;/&lt;game web host&gt;/static/app/&lt;version&gt;/locale/`. A script that is not one is logged and skipped.</summary>
    public static SpeciesNames Load(string mirrorDir, string gameWebHost, TextWriter? log = null)
    {
        var app = Path.Combine(mirrorDir, gameWebHost.ToLowerInvariant(), "static", "app");
        if (!Directory.Exists(app))
        {
            log?.WriteLine($"species names: no folder {app}: trophy shots match by the English name only");
            return None;
        }
        List<(string, string)> names = [];
        var scripts = 0;
        foreach (var file in Directory.EnumerateFiles(app, "*.js", SearchOption.AllDirectories).Where(f => Path.GetFileName(Path.GetDirectoryName(f)) == "locale"))
            try
            {
                foreach (var (key, text) in PageTexts.ReadScript(File.ReadAllText(file)))
                    if (DefineOf(key) is { } define)
                        names.Add((define, text));
                scripts++;
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                log?.WriteLine($"species names: {file} is not read ({e.Message})");
            }
        log?.WriteLine($"species names: {scripts} locale scripts, {names.Count} names");
        return new(names);
    }

    /// <summary>The define a locale key names a species by (`hun_species_moose`, `animal_name_moose`: `moose`); null for any other key.</summary>
    static string? DefineOf(string key) =>
        key.StartsWith("hun_species_", StringComparison.Ordinal) ? key["hun_species_".Length..] : key.StartsWith("animal_name_", StringComparison.Ordinal) ? key["animal_name_".Length..] : null;
}
