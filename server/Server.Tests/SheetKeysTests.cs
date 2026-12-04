using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The keys the score sheet sends for its labels all have a text in the website's resx (<c>Sheet.&lt;key&gt;</c>): a key without one shows the English the server sent, in every language.</summary>
public class SheetKeysTests
{
    static HashSet<string> SheetTexts()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "hunter-resurgence.slnx"))) dir = dir.Parent!;
        return [.. Regex.Matches(File.ReadAllText(Path.Combine(dir.FullName, "src", "Ui", "Strings.resx")), @"name=""Sheet\.([^""]+)""").Select(m => m.Groups[1].Value)];
    }

    static JsonObject Side(int points) => O($$"""{"f": 750, "h": [100, 100, 100, 100], "g": [{{string.Join(", ", Enumerable.Range(1, points).Select(i => $"[100, {i}]"))}}]}""");

    static JsonObject Tines() => O("""{"inside_span_main_beam": 500, "left": {"length_main_beam": 700, "length_tines": [100, 100, 100], "circumference_burr": 100, "circumference_main_beam": 100}, "right": {"length_main_beam": 700, "length_tines": [100, 100, 100], "circumference_burr": 100, "circumference_main_beam": 100}}""");

    [Fact]
    public void EveryKeyOfTheSheetHasATextInTheWebsite()
    {
        var wanted = new SortedSet<string>(ScorePage.Keys.Append("score_none"));
        // the whitetail's seven G rows and the mule deer's four, the tines sheets of the sambar (two tines) and the axis deer (three)
        foreach (var (species, features) in new (int, JsonNode)[]
                 {
                     (0, new JsonObject { ["right"] = Side(7), ["left"] = Side(7), ["b"] = 500, ["c"] = 600, ["d"] = 400 }),
                     (1, new JsonObject { ["right"] = Side(4), ["left"] = Side(4), ["b"] = 500, ["c"] = 600, ["d"] = 400 }),
                     (44, Tines()), (54, Tines()),
                 })
        {
            var sheet = Scoring.SheetData(species, features);
            foreach (var list in new[] { "facts", "rows", "sums" })
                foreach (var item in sheet[list]!.AsArray())
                    if (item!["key"] is JsonValue key) wanted.Add(((string)key!).Split(':')[0]);
            Assert.NotEmpty(sheet["rows"]!.AsArray());
            // every label of the typical sheet has a key, but the rows past the ones the original names ("G-8")
            Assert.All(sheet["rows"]!.AsArray(), r => Assert.NotNull(r!["key"]));
        }
        var texts = SheetTexts();
        Assert.Equal([], wanted.Where(k => !texts.Contains(k)).ToArray());
        Assert.True(wanted.Count > 60);
    }
}
