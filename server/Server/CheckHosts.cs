// `check-hosts [--allow <name>]...`: before turning direct mode on (docs/server.md#the-game-without-the-player-kit), what the game would be served that names a host: the text files of the
// mirror's `game_web_host` folder, the recordings, and the stored links (the accounts' avatar links, the restored profiles, the trophy rows). Counts and sources only, never the content.
// The canonical host is counted per written form (the reply rewrite covers each); every other name under the registrable domain of `game_web_host` or `game_direct_host` is listed with
// its count and sources, since the rewrite does not cover it; and every `http://` address on a game host. Exit 1 when such another name is not allowed by `--allow`.
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.StaticFiles;

namespace Resurgence.Server;

public static class CheckHosts
{
    const int ListedSources = 10;
    static readonly FileExtensionContentTypeProvider Mime = new();
    static readonly string[] Forms = ["launch", "https", "http", "json_https", "json_http", "encoded_https", "encoded_http", "relative", "bare"];
    static readonly Regex PercentEscape = new("%[0-9a-f]{2}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>`--allow` values and the exit code: 0, or 1 when a name the rewrite does not cover is not allowed.</summary>
    public static int Run(Replay.Game game, Store? store, IReadOnlyCollection<string> allow, TextWriter output)
    {
        var canonical = game.GameWeb;
        var direct = ((string?)game.Cfg["game_direct_host"])?.ToLowerInvariant();
        var c = Regex.Escape(canonical);
        var form = new Regex($@"(?:(?<launch>{Regex.Escape(ProtocolLiterals.LaunchScheme)}://)|(?<https>https://)|(?<http>http://)|(?<json_https>https:\\/\\/)|(?<json_http>http:\\/\\/)"
                             + $@"|(?<encoded_https>https%3A%2F%2F)|(?<encoded_http>http%3A%2F%2F)|(?<relative>//))?{c}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // ponytail: the registrable domain is the last two labels; a suffix such as co.uk needs the public suffix list
        var domains = new[] { canonical, direct }.OfType<string>().Select(h => string.Join('.', h.Split('.')[^2..])).Distinct().Select(Regex.Escape);
        var names = new Regex($@"(?<![a-z0-9.-])(?:[a-z0-9-]+\.)*(?:{string.Join('|', domains)})(?![a-z0-9-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var gameHosts = Replay.HostKeys.Select(k => ((string)game.Cfg[k]!).ToLowerInvariant()).Append(direct).OfType<string>().Distinct().Select(Regex.Escape);
        var plain = new Regex($@"http://(?:{string.Join('|', gameHosts)})(?![a-z0-9.-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        var forms = Forms.ToDictionary(f => f, _ => 0);
        Dictionary<string, (int Count, SortedSet<string> Sources)> others = [], http = [];
        static void Note(Dictionary<string, (int Count, SortedSet<string> Sources)> d, string key, string source)
        {
            var (count, sources) = d.TryGetValue(key, out var seen) ? seen : (0, new SortedSet<string>(StringComparer.Ordinal));
            sources.Add(source);
            d[key] = (count + 1, sources);
        }
        foreach (var (source, text) in Texts(game, store))
        {
            foreach (Match m in form.Matches(text))
                forms[Forms.First(f => f == "bare" || m.Groups[f].Success)]++;
            foreach (Match m in names.Matches(PercentEscape.Replace(text, " ")))  // `%2Fapi.<domain>` names `api.<domain>`
                if (m.Value.ToLowerInvariant() is var name && name != canonical && name != direct)
                    Note(others, name, source);
            foreach (Match m in plain.Matches(text))
                Note(http, m.Value.ToLowerInvariant(), source);
        }

        output.WriteLine($"{canonical}: the game web host, rewritten to {direct ?? "(game_direct_host unset)"} in each form but the launch URL's");
        foreach (var (f, n) in forms)
            output.WriteLine($"  {f,-14} {n}");
        void List(string title, Dictionary<string, (int Count, SortedSet<string> Sources)> found, Func<string, string> mark)
        {
            output.WriteLine(found.Count == 0 ? $"{title}: none" : $"{title}:");
            foreach (var (key, (count, sources)) in found.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                output.WriteLine($"  {key} {count}{mark(key)} in {string.Join(", ", sources.Take(ListedSources))}{(sources.Count > ListedSources ? $" and {sources.Count - ListedSources} more" : "")}");
        }
        var allowed = allow.Select(a => a.ToLowerInvariant()).ToHashSet();
        List("other names under the same domain, not rewritten", others, name => allowed.Contains(name) ? " (allowed)" : "");
        List("http:// addresses on a game host", http, _ => "");
        return others.Keys.All(allowed.Contains) ? 0 : 1;
    }

    /// <summary>Each text the game may be served that the check reads, with where it is from.</summary>
    static IEnumerable<(string Source, string Text)> Texts(Replay.Game game, Store? store)
    {
        var mirror = Path.Combine(game.MirrorDir, game.GameWeb);
        if (Directory.Exists(mirror))
            foreach (var file in Directory.EnumerateFiles(mirror, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var body = File.ReadAllBytes(file);
                if (DirectHost.IsText(Mime.TryGetContentType(file, out var type) ? type : null, body))
                    yield return ("mirror/" + Path.GetRelativePath(mirror, file).Replace('\\', '/'), Encoding.Latin1.GetString(body));
            }
        foreach (var (key, hit) in game.Table.Entries)
        {
            var source = $"recording {key.Method} {key.Host}{key.Path}";
            yield return (source, string.Join("\n", hit.Headers.Select(h => h.Item2)));
            if (DirectHost.IsText(DirectHost.ContentType(hit.Headers), hit.Body))
                yield return (source, Encoding.Latin1.GetString(hit.Body));
        }
        if (store is null) yield break;
        foreach (var (_, url) in store.AvatarUrls())
            yield return ("accounts.avatar_url", url);
        List<long> accounts;
        using (var all = store.Open())
            accounts = [.. all.Rows("SELECT id FROM accounts").Select(r => (long)r[0]!)];
        foreach (var account in accounts)  // the per-player tables are read one account at a time
        {
            using var con = store.Open(account);
            foreach (var (table, column) in new[] { ("profile", "body"), ("trophies", "node") })
                foreach (var row in con.Rows($"SELECT {column} FROM {table} WHERE account_id = $a"))
                    yield return ($"{table}.{column}", (string)row[0]!);
        }
    }
}
