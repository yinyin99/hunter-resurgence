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

    // the families whose sheet is not worked as a table here yet: a family that gets one leaves this list, and a new family is not in it, so it fails the test below until it has a sheet
    static readonly HashSet<string> NoSheetYet = ["weight_mg", "weight_kg", "weight_g", "turkey", "pheasant", "cic_roe", "cic_red", "cic_fallow"];  // the weight families after the pound one: the original draws no table for them

    static JsonObject Antler(int points) =>
        O("{\"circumference_h1\": 200, \"circumference_h2\": 180, \"circumference_h3\": 160, \"circumference_h4\": 140, \"palm_length\": 300, \"palm_width\": 200, \"points\": ["
          + string.Join(", ", Enumerable.Range(0, points + 1).Select(i => $"{{\"length\": {(i == 0 ? 60000 : 3000)}, \"type\": {i}}}"))
          + "], \"abnormals\": [{\"length\": 500}, {\"length\": 400}], \"crown_points\": [{\"length\": 300}]}");

    [Fact]
    public void EveryKeyOfEverySheetTheServerCanSendHasATextInTheWebsite()
    {
        var wanted = new SortedSet<string>(ScorePage.Keys.Append("score_none"));
        var drawn = new HashSet<string>();
        // every species of the facts file, made from an antler event as a harvest sends it: the most points a species labels (the whitetail's seven G rows), and one more than any row has a label for
        foreach (var (species, family) in Facts.Default.Families)
            foreach (var points in new[] { 3, 7, 9 })
            {
                var e22 = O("""{"event": 22, "greatest_spread": 900, "tip_to_tip_spread": 800, "inside_spread_of_main_beams": 700, "weight": 9000, "volume": 200000, "color": 2, "pearling": 1, "coronets": 1, "age_rings": 1, "horn_curve": 1}""");
                (e22["left_antler"], e22["right_antler"]) = (Antler(points), Antler(points));
                var e7 = O($$"""{"event": 7, "species": {{species % 100}}, "gender": 0, "weight_grams": 200000, "feature": 200000000}""");
                var features = Scoring.Features(species, e7, e22, JsonValue.Create(1.0));
                var sheet = Scoring.SheetData(species, features, e7["weight_grams"]);
                if (!NoSheetYet.Contains(family))
                {
                    // only a typical deer's sheet and a tines sheet are what an older launcher draws; every other sheet must come as an empty "antler" one with the real sheet in `worked`: at the top level
                    // an older launcher would put its rows in its tines table
                    if (family == "tines" || species is 0 or 1 or 6 or 26) Assert.Null(sheet["worked"]);
                    else
                    {
                        Assert.True(sheet["worked"] is JsonObject, $"species {species} ({family}) has its sheet at the top level, an older launcher would draw its rows wrongly");
                        Assert.Equal("antler", (string)sheet["kind"]!);
                        Assert.All(new[] { "facts", "rows", "abnormal", "sums" }, k => Assert.Empty(sheet[k]!.AsArray()));
                        sheet = (JsonObject)sheet["worked"]!;
                    }
                    var expected = family switch { "bc_deer" or "elk" => "score", "moose" => "moose", "bovid" => "horn", "sheep" => "sheep", "skull" => "skull", "weight_lb" => "weight", "tusks" => "tusks", "cic_horn" => "cic", "caribou" => "reindeer", _ => "antler" };
                    Assert.Equal(expected, (string)sheet["kind"]!);
                }
                else Assert.Null(sheet["worked"]);
                var kind = (string)sheet["kind"]!;
                if (sheet["rows"]!.AsArray().Count == 0)
                {
                    Assert.True(NoSheetYet.Contains(family), $"species {species} ({family}) has no worked sheet and is not listed as one that has none yet");
                    continue;
                }
                Assert.DoesNotContain(family, NoSheetYet);
                drawn.Add(family);
                Assert.Contains(kind, new[] { "score", "moose", "horn", "sheep", "reindeer", "skull", "weight", "tusks", "cic", "antler" });
                foreach (var list in new[] { "facts", "rows", "sums" })
                    foreach (var item in sheet[list]!.AsArray())
                        if (item!["key"] is JsonValue key) wanted.Add(((string)key!).Split(':')[0]);
                // every label of a sheet has a key, but the rows past the ones the original names ("G-8")
                Assert.All(sheet["rows"]!.AsArray(), r => Assert.True(r!["key"] is not null || ((string)r["label"]!).StartsWith("G-"), $"species {species}: {r["label"]} has no key"));
            }
        Assert.Equal(["bc_deer", "bovid", "caribou", "cic_horn", "elk", "moose", "sheep", "skull", "tines", "tusks", "weight_lb"], drawn.Order());
        var texts = SheetTexts();
        Assert.Equal([], wanted.Where(k => !texts.Contains(k)).ToArray());
        Assert.True(wanted.Count > 100);
    }
}
