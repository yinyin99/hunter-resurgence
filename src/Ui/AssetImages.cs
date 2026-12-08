using System.Collections.Concurrent;
using System.Text;

namespace Resurgence.Ui;

/// <summary>The operator's pictures for the asset slots: one file per slot name, served at /images/ by the website (IMAGES_DIR, docs/images.md); the launcher gets the website's list from /images.json. None: every slot is its labelled box. /images-missing.json lists the slots of <see cref="AssetSlots"/> without a file, and under seenWithoutFile the ones pages drew without one that it does not know.</summary>
public sealed class AssetImages
{
    /// <summary>The file types served; no SVG, because an SVG opened directly from our origin can run script. A .webm plays as a muted looping video (the original landing page's background).</summary>
    public static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".webm"];

    const int MaxMissing = 10_000;

    /// <summary>The pictures, their origin and the number of <see cref="Replace"/> calls, swapped as one so a reader never sees one without the others.</summary>
    sealed record State(Dictionary<string, string> Urls, string Origin, int Version);

    volatile State state;
    readonly ConcurrentDictionary<string, string> missing = new(StringComparer.Ordinal);

    /// <summary>What the website's addresses start with: "" on the website itself, the server's address in the launcher. The hunt page's organ pictures (<c>/hunters/_organs/</c>) are on it.</summary>
    public string Origin => state.Origin;

    /// <summary>0 until <see cref="Replace"/> runs; the shell cascades it as "Pictures", so the components that draw a picture draw again when it changes.</summary>
    public int Version => state.Version;

    /// <summary>No picture is known: every slot is its labelled box.</summary>
    public bool Empty => state.Urls.Count == 0;

    /// <summary>Raised by <see cref="Replace"/>, on the thread that called it.</summary>
    public event Action? Changed;

    /// <summary>The pictures of <paramref name="index"/> (file name → version, as <see cref="Index"/> gives it) at <paramref name="origin"/>/images/; "" is this site.</summary>
    public AssetImages(IReadOnlyDictionary<string, string> index, string origin = "") => state = Build(index, origin, 0);

    /// <summary>The launcher's list arrived after the first fetch failed (#1118): its pictures replace the known ones (none).</summary>
    public void Replace(IReadOnlyDictionary<string, string> index, string origin)
    {
        state = Build(index, origin, state.Version + 1);
        Changed?.Invoke();
    }

    static State Build(IReadOnlyDictionary<string, string> index, string origin, int generation)
    {
        var urls = new Dictionary<string, string>();
        // the launcher's index comes from the network: only picture names, and name and version escaped, so a URL stays one /images/ file
        // and cannot leave the url('...') of MapPlaceholder
        foreach (var (file, version) in index.OrderBy(e => e.Key, StringComparer.Ordinal))
            if (version is not null && Picture(file))
                // first in ordinal order wins on a duplicate key; ?v= changes with the file, so it can be cached for good
                urls.TryAdd(Key(Path.GetFileNameWithoutExtension(file)), origin + "/images/" + Uri.EscapeDataString(file) + "?v=" + Uri.EscapeDataString(version));
        return new(urls, origin, generation);
    }

    /// <summary>The URL of the picture of slot <paramref name="name"/>, or null (the box).</summary>
    public string? Url(string name) => state.Urls.GetValueOrDefault(Key(name));

    /// <summary>Notes that slot <paramref name="name"/> was drawn as its box on the page at <paramref name="path"/> (the URL path, no query); the first page of each key is kept, 10 000 keys at most. A signed-in page keeps only its first segment (/messages/&lt;handle&gt; → /messages), because the list is public. Read by /images-missing.json (docs/images.md): the keys <see cref="AssetSlots"/> does not list.</summary>
    public void NoteMissing(string name, string path)
    {
        var key = Key(name);
        // ContainsKey takes no lock, Count locks the whole dictionary: Count runs only for a new key
        if (missing.ContainsKey(key) || missing.Count >= MaxMissing) return;
        missing.TryAdd(key, LauncherGuard.NeedsSession(path) ? "/" + path.Trim('/').Split('/')[0] : path);
    }

    /// <summary>The keys noted by <see cref="NoteMissing"/>, sorted: key → first page.</summary>
    public SortedDictionary<string, string> Missing => new(missing, StringComparer.Ordinal);

    /// <summary>Lower case; every run of characters outside a-z and 0-9 becomes one '-'; no '-' at either end. "species-Alpine Ibex" → "species-alpine-ibex".</summary>
    public static string Key(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name.ToLowerInvariant())
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
                sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-')
                sb.Append('-');
        }
        if (sb.Length > 0 && sb[^1] == '-')
            sb.Length--;
        return sb.ToString();
    }

    /// <summary>The slot of a species' picture: "species-" and its name without the antler type, so the typical and the non-typical deer boards share the picture: "Mule Deer (Non-Typical)" → "species-Mule Deer" (<see cref="Key"/> makes "species-mule-deer").</summary>
    public static string SpeciesSlot(string name) => "species-" + name.Split(" (")[0];

    /// <summary>The pictures in <paramref name="dir"/>: file name → version (the file's time, hex ticks). Null or missing folder: none. Read once at start: the operator restarts the website after changing the files.</summary>
    public static Dictionary<string, string> Index(string? dir) =>
        string.IsNullOrEmpty(dir) || !Directory.Exists(dir) ? []
        : Directory.EnumerateFiles(dir).Where(f => Picture(Path.GetFileName(f)))
            .ToDictionary(f => Path.GetFileName(f), f => File.GetLastWriteTimeUtc(f).Ticks.ToString("x"));

    // a dot file is never served (PhysicalFileProvider hides it); no SVG (see Extensions)
    static bool Picture(string file) => !file.StartsWith('.') && Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);
}
