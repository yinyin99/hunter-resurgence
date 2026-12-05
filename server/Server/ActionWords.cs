using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Resurgence.Server;

/// <summary>The words the languages' replies use for a weapon's action (`Bolt Action`, `Lever Action`, …), learned from the replies themselves, to catch the original's slips such as a bolt action rifle named `… de alavanca`
/// (lever) in one language. A word is a marker of an action when, in some language with at least three weapons of the action, it is in half of their names and in at most 5 % of the other weapons' names, and in no other
/// language it marks another action. A game name that holds a marker of another action and none of its own action's is a slip: the English name stays (<see cref="MissionTextsTool.NamesOf"/>).</summary>
public sealed partial class ActionWords
{
    static readonly string[] Phrases = ["Bolt Action", "Lever Action", "Pump Action", "Break Action", "Semi-Automatic"];

    [GeneratedRegex(@"\p{L}{4,}", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    readonly Dictionary<string, string> markers;

    ActionWords(Dictionary<string, string> markers) => this.markers = markers;

    static string? ActionOf(string english) => Phrases.FirstOrDefault(p => english.Contains(p, StringComparison.Ordinal));

    static HashSet<string> WordsOf(string name) => [.. Word().Matches(name.Split('\n')[0].ToLowerInvariant()).Select(m => m.Value)];

    /// <summary>The markers of the replies (one per language) against the English catalogue's weapons (category 1).</summary>
    public static ActionWords From(JsonObject english, IEnumerable<JsonObject> replies)
    {
        var weapons = (english["items"] as JsonArray ?? []).OfType<JsonObject>().Where(o => Py.IsNum(o["id"]) && Py.IsNum(o["cat"]) && Py.L(o["cat"]) == 1 && o["name"] is JsonValue).ToList();
        Dictionary<string, HashSet<string>> pooled = new(StringComparer.Ordinal);
        foreach (var reply in replies)
        {
            var local = (reply["items"] as JsonArray ?? []).OfType<JsonObject>().Where(o => Py.IsNum(o["id"])).GroupBy(o => Py.L(o["id"])).ToDictionary(g => g.Key, g => g.First());
            var named = weapons.Where(w => local.ContainsKey(Py.L(w["id"]))).Select(w => (Action: ActionOf((string)w["name"]!), Words: local[Py.L(w["id"])]["name"] is JsonValue v && v.TryGetValue<string>(out var n) ? WordsOf(n) : [])).ToList();
            foreach (var action in Phrases)
            {
                var mine = named.Where(n => n.Action == action).ToList();
                var others = named.Where(n => n.Action != action).ToList();
                if (mine.Count < 3)
                    continue;
                foreach (var g in mine.SelectMany(n => n.Words).GroupBy(w => w).Where(g => g.Count() >= mine.Count / 2.0 && g.Count() >= 3 && others.Count(o => o.Words.Contains(g.Key)) <= 0.05 * others.Count))
                    (pooled.TryGetValue(g.Key, out var set) ? set : pooled[g.Key] = []).Add(action);
            }
        }
        return new(pooled.Where(p => p.Value.Count == 1).ToDictionary(p => p.Key, p => p.Value.First(), StringComparer.Ordinal));
    }

    /// <summary>Does the game's name hold a marker of another action than the English name's, and none of its own?</summary>
    public bool Slip(string english, string game)
    {
        if (ActionOf(english) is not { } action)
            return false;
        var found = WordsOf(game).Where(markers.ContainsKey).Select(w => markers[w]).ToHashSet();
        return found.Count > 0 && !found.Contains(action);
    }
}
