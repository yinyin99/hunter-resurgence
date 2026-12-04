using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The worked sheet of the deer, elk, moose and bison families (<see cref="Scoring.SheetData"/>) gives the numbers the original site's own sheet script worked out from the same measurements
/// (sheet-vectors.json: invented measurements as the server sends them, and the rows, columns and totals the script printed for them).</summary>
public class SheetVectorTests
{
    static readonly JsonArray Cases = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sheet-vectors.json")))!.AsArray();

    public static TheoryData<string> Names() => [.. Cases.Select(c => (string)c!["name"]!)];

    /// <summary>The sheet a launcher that knows it draws: the `worked` member, which every sheet but a typical deer's and a tines sheet must have (one at the top level would be drawn wrongly by a launcher that does not know its kind).</summary>
    static JsonObject Worked(JsonObject data)
    {
        Assert.True(data["worked"] is JsonObject, $"a {data["kind"]} sheet at the top level: an older launcher would draw its rows");
        return (JsonObject)data["worked"]!;
    }

    static JsonObject Worked(int species, JsonObject data) => species is 0 or 1 or 6 or 26 or 44 or 45 or 54 ? data : Worked(data);

    static double D(JsonNode? n) => (double)n!;
    static void Same(double expected, JsonNode? actual, string what) => Assert.True(Math.Abs(expected - D(actual)) < 0.00005, $"{what}: expected {expected}, got {D(actual)}");
    // a cell the original leaves empty is empty here too
    static void Value(JsonNode? expected, JsonNode? actual, string what)
    {
        if (expected is null) Assert.True(actual is null, $"{what}: expected none, got {actual}");
        else Same(D(expected), actual, what);
    }
    static JsonObject Item(JsonArray list, string key) => list.Cast<JsonObject>().First(x => (string?)x["key"] == key);
    static JsonObject[] Items(JsonArray list, string key) => [.. list.Cast<JsonObject>().Where(x => (string?)x["key"] == key)];

    [Theory]
    [MemberData(nameof(Names))]
    public void TheSheetHasTheOriginalsNumbers(string name)
    {
        var c = Cases.Cast<JsonObject>().Single(x => (string)x["name"]! == name);
        var (species, features, o) = ((int)c["species"]!, c["features"]!, c["original"]!.AsObject());
        var weight = c["weight"];  // the kill's weight in grams, for the sheets that print it
        var sheet = Worked(species, Scoring.SheetData(species, features, weight));
        var rows = sheet["rows"]!.AsArray();
        var sums = sheet["sums"]!.AsArray();
        var score = D(Scoring.Score(species, features, weight, null).Score);
        switch ((string)sheet["kind"]!)
        {
            case "score":
            {
                var nonTypical = Scoring.NON_TYPICAL.Contains(species);
                var worked = rows.Skip(nonTypical ? 0 : 1).SkipLast(1).Cast<JsonObject>().ToList();  // an E row comes first, the totals last
                var expected = o["rows"]!.AsArray();
                Assert.Equal(expected.Count, worked.Count);
                for (var i = 0; i < worked.Count; i++)
                {
                    Assert.Equal((string)expected[i]![0]!, (string)worked[i]["key"]!);
                    for (var k = 0; k < 3; k++) Same(D(expected[i]![k + 1]), worked[i]["abc"[k].ToString()], $"{name} row {i} column {k}");
                }
                Pairs(o["abnormal"]!.AsArray(), sheet["abnormal"]!.AsArray(), name);
                Assert.Equal(o["crown"] is not null, sheet["crown"] is not null);
                if (o["crown"] is JsonArray crown) Pairs(crown, sheet["crown"]!.AsArray(), name);
                var facts = sheet["facts"]!.AsArray();
                Assert.Equal(o["points"]!.AsArray().Select(D), [D(facts[0]!["value"]), D(facts[1]!["value"])]);
                for (var i = 0; i < 3; i++) Same(D(o["facts"]![i]), facts[i + 2]!["value"], $"{name} fact {i}");
                Same(D(o["spreadCredit"]), Item(sums, "score_column:1")["value"], "column 1");
                Same(D(o["rightTotal"]), Item(sums, "score_column:2")["value"], "column 2");
                Same(D(o["leftTotal"]), Item(sums, "score_column:3")["value"], "column 3");
                Same(D(o["differenceTotal"]), Item(sums, "score_deer_subtract_column_4")["value"], "subtract column 4");
                Same(D(o["differenceTotal"]), rows[^1]["c"], "total of column 4");
                Same(D(o["rightTotal"]), rows[^1]["a"], "total of column 2");
                Same(D(o["leftTotal"]), rows[^1]["b"], "total of column 3");
                var subtotals = Items(sums, "score_subtotal");
                Same(D(o["subtotal"]), subtotals[0]["value"], "subtotal");
                if (!nonTypical) Same(D(o["abnormalTotal"]), rows[0]["c"], "E");
                if (o["crown"] is not null) Same(D(o["crownTotal"]), Item(sums, "score_total_suffix:I")["value"], "total I");
                if (nonTypical)
                {
                    Same(D(o["nonTypicalSubtotal"]), subtotals[1]["value"], "subtotal after the subtraction");
                    Same(D(o["abnormalTotal"]), Item(sums, "score_deer_add_abnormal")["value"], "add line E");
                    Same(D(o["nonTypicalTotal"]), Item(sums, "score_total")["value"], "total");
                }
                else
                    Same(D(o["subtotal"]) - D(o["differenceTotal"]), Item(sums, "score_total")["value"], "total");
                // and the total is the score the server pays for (the sheet prints rounded rows, the score is not rounded between them)
                Assert.True(Math.Abs(D(Item(sums, "score_total")["value"]) - score) < 0.0005, $"{name}: the total {Item(sums, "score_total")["value"]}, the score {score}");
                break;
            }
            case "moose":
            {
                var pair = sheet["abnormal"]!.AsArray().Single()!;
                Assert.Equal(o["abnormal"]!.AsArray().Select(D), [D(pair["right"]), D(pair["left"])]);
                Same(D(o["abnormalTotal"]), rows[0]["c"], "B");
                Same(D(o["spread"]), sheet["facts"]![0]!["value"], "spread");
                var expected = o["rows"]!.AsArray();
                for (var i = 0; i < expected.Count; i++)
                {
                    var row = rows[i + 1]!;
                    Assert.Equal((string)expected[i]![0]!, (string)row["key"]!);
                    for (var k = 0; k < 3; k++) Same(D(expected[i]![k + 1]), row["abc"[k].ToString()], $"{name} row {i} column {k}");
                }
                Same(D(o["spread"]), Item(sums, "score_column:1")["value"], "column 1");
                Same(D(o["column1"]), Item(sums, "score_column:2")["value"], "column 2");
                Same(D(o["column2"]), Item(sums, "score_column:3")["value"], "column 3");
                Same(D(o["subtotal"]), Item(sums, "score_subtotal")["value"], "subtotal");
                Same(D(o["column3"]), Item(sums, "score_deer_subtract_column_4")["value"], "subtract column 4");
                Same(D(o["column3"]), rows[^1]["c"], "total of column 4");
                // the page prints the score as the total, and the original's rounded rows add up to it (to a rounding step: the score is worked from the unrounded ones)
                Assert.True(Math.Abs(D(o["subtotal"]) - D(o["column3"]) - D(Item(sums, "score_total")["value"])) < 0.0005, $"{name}: rows {D(o["subtotal"]) - D(o["column3"])}, total {Item(sums, "score_total")["value"]}");
                Assert.True(Math.Abs(D(o["subtotal"]) - D(o["column3"]) - score) < 0.0005);
                break;
            }
            case "horn":
            {
                for (var i = 0; i < 2; i++) Same(D(o["notCounted"]![i]), sheet["facts"]![i]!["value"], $"{name} spread {i}");
                var expected = o["rows"]!.AsArray();
                Assert.Equal(expected.Count, rows.Count);
                for (var i = 0; i < rows.Count; i++)
                {
                    Assert.Equal((string)expected[i]![0]!, (string)rows[i]!["label"]!);
                    for (var k = 0; k < 3; k++) Same(D(expected[i]![k + 1]), rows[i]!["abc"[k].ToString()], $"{name} row {i} column {k}");
                    if (expected[i]![4] is { } place) Same(D(place), rows[i]!["location"], $"{name} location {i}");
                    else Assert.Null(rows[i]!["location"]);
                }
                Same(D(o["column1"]), sums[0]!["value"], "column 1");
                Same(D(o["column2"]), sums[1]!["value"], "column 2");
                Same(D(o["subtotal"]), sums[2]!["value"], "subtotal");
                Same(D(o["column3"]), sums[3]!["value"], "subtract column 3");
                Same(D(o["total"]), sums[4]!["value"], "final score");
                Assert.True(Math.Abs(D(o["total"]) - score) < 0.0005, $"{name}: the final score {o["total"]}, the score {score}");  // rounded rows against unrounded values: ten rounding steps at most
                break;
            }
            case "skull":
                Same(D(o["length"]), rows[0]["c"], "length");
                Same(D(o["width"]), rows[1]["c"], "width");
                Same(D(o["total"]), sums[0]["value"], "total");
                Same(score, sums[0]["value"], "the total is the score");
                break;
            case "weight":
                Assert.Single(rows);
                Same(D(o["weight"]), rows[0]["c"], "weight");
                Same(score, rows[0]["c"], "the weight is the score");
                break;
            case "tusks":
            {
                var expected = o["rows"]!.AsArray();
                for (var i = 0; i < expected.Count; i++)
                {
                    Assert.Equal((string)expected[i]![0]!, (string)rows[i]!["key"]!);
                    for (var k = 0; k < 3; k++) Value(expected[i]![k + 1], rows[i]!["abc"[k].ToString()], $"{name} row {i} column {k}");
                }
                for (var k = 0; k < 3; k++) Same(D(o["totals"]![k]), rows[3]!["abc"[k].ToString()], $"{name} total {k}");
                for (var k = 0; k < 3; k++) Same(D(o["summary"]![k]![1]), sums[k]!["value"], $"{name} summary {k}");  // each column times its factor
                Same(score, sums[3]!["value"], "the total is the score");
                Assert.True(Math.Abs(D(sums[0]!["value"]) + D(sums[1]!["value"]) + D(sums[2]!["value"]) - score) < 0.0005, $"{name}: the columns add up to {score}");
                break;
            }
            case "sheep":
            {
                Same(D(o["greatestSpread"]), sheet["facts"]![0]!["value"], "greatest spread");
                Same(D(o["tipToTipSpread"]), sheet["facts"]![1]!["value"], "tip to tip spread");
                var expected = o["rows"]!.AsArray();
                Assert.Equal(expected.Count + 1, rows.Count);  // the Total row is the last
                for (var i = 0; i < expected.Count; i++)
                {
                    Assert.Equal((string)expected[i]![0]!, (string)rows[i]!["key"]!);
                    for (var k = 0; k < 3; k++) Value(expected[i]![k + 1], rows[i]!["abc"[k].ToString()], $"{name} row {i} column {k}");
                }
                Same(D(o["column1"]), rows[^1]["a"], "total of column 1");
                Same(D(o["column2"]), rows[^1]["b"], "total of column 2");
                Same(D(o["column3"]), rows[^1]["c"], "total of column 3");
                Same(D(o["column1"]), sums[0]!["value"], "column 1");
                Same(D(o["column2"]), sums[1]!["value"], "column 2");
                Same(D(o["column1"]) + D(o["column2"]), sums[2]!["value"], "subtotal");
                Same(D(o["column3"]), sums[3]!["value"], "subtract column 3");
                Same(D(o["total"]), sums[4]!["value"], "total");
                Assert.True(Math.Abs(D(o["total"]) - score) < 0.00015, $"{name}: the total {o["total"]}, the score {score}");
                break;
            }
            case "reindeer":
            {
                for (var i = 0; i < 3; i++) Same(D(o["notCounted"]![i]), sheet["facts"]![i]!["value"], $"{name} spread {i}");
                var expected = o["rows"]!.AsArray();
                Assert.Equal(expected.Count, rows.Count);
                for (var i = 0; i < expected.Count; i++)
                {
                    Assert.Equal((string)expected[i]![0]!, (string)rows[i]!["label"]!);  // the original's rows have English labels, no keys
                    Same(D(expected[i]![1]), rows[i]!["a"], $"{name} row {i} right");
                    Same(D(expected[i]![2]), rows[i]!["b"], $"{name} row {i} left");
                    if (i < 2)
                    {
                        // the point counts show no difference: the original's counts them (0 for these cases, which have as many on both antlers), the score does not
                        Assert.Equal(D(expected[i]![1]), D(expected[i]![2]));
                        Assert.Null(rows[i]!["c"]);
                    }
                    // a row's difference is of the two lengths in millimetres, as the score takes it: the original's is of the two rounded inches, up to 0.0001 apart
                    else Assert.True(Math.Abs(D(expected[i]![3]) - D(rows[i]!["c"])) < 0.00015, $"{name} row {i} difference: the original {expected[i]![3]}, here {rows[i]!["c"]}");
                }
                Same(D(o["spreadCredit"]), sums[0]!["value"], "spread credit");
                Same(D(o["column1"]), sums[1]!["value"], "column 1");
                Same(D(o["column2"]), sums[2]!["value"], "column 2");
                Same(D(o["subtotal"]), sums[3]!["value"], "subtotal");
                Assert.True(Math.Abs(D(o["column3"]) - D(sums[4]!["value"])) < 0.0015, $"{name} column 3: the original {o["column3"]}, here {sums[4]!["value"]}");  // twelve rows, up to 0.0001 each
                // the sheet adds up to itself and to the trophy score, to every printed decimal (the original's own sheet is up to 0.0015 off the score)
                Same(D(sums[3]!["value"]) - D(sums[4]!["value"]), sums[5]!["value"], $"{name}: the final score is the subtotal less column 3");
                Same(score, sums[5]!["value"], $"{name}: the final score is the trophy score");
                Assert.True(Math.Abs(D(o["total"]) - score) < 0.0015, $"{name}: the original's final score {o["total"]}, the score {score}");
                break;
            }
            case "cic":
            {
                // the original's pair of horns is one row with the right horn's length beside it; here it is two rows
                var at = 0;
                foreach (var row in o["rows"]!.AsArray().Cast<JsonArray>())
                {
                    var r = rows[at++]!;
                    Assert.Equal(((string)row[0]!).Length == 0 ? null : (string)row[0]!, (string?)r["no"]);
                    Value(row[2], r["a"], $"{name} {row[1]} measurement");
                    Value(row[4], r["b"], $"{name} {row[1]} total");
                    Value(row[6], r["c"], $"{name} {row[1]} points");
                    if (row[5] is not null) Same(D(row[5]), r["c"], $"{name} {row[1]} average");
                    if (row[3] is not null) Same(D(row[3]), rows[at++]!["a"], $"{name} {row[1]} right measurement");
                }
                Assert.Equal(rows.Count, at);
                Same(D(o["total"]), sums[0]!["value"], "total");
                Assert.True(Math.Abs(D(o["total"]) - score) < 0.002, $"{name}: the total {o["total"]}, the score {score}");  // four values rounded to three decimals
                break;
            }
            default:
                Assert.Fail($"{name}: a sheet of kind {sheet["kind"]}");
                break;
        }
    }

    static void Pairs(JsonArray expected, JsonArray actual, string name)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Same(D(expected[i]![0]), actual[i]!["right"], $"{name} pair {i}");
            Same(D(expected[i]![1]), actual[i]!["left"], $"{name} pair {i}");
        }
    }

    // an older launcher draws a sheet of kind "antler" with its rows, the species' guide picture and nothing else, and a sheet of kind "score" as a typical deer's with the diagram picture, which
    // only four deer have: every other sheet must give it nothing to draw wrongly and no other picture
    [Theory]
    [InlineData(8, "moose")]
    [InlineData(24, "horn")]
    [InlineData(42, "horn")]
    [InlineData(3, "score")]
    [InlineData(38, "score")]
    [InlineData(100, "score")]
    [InlineData(101, "score")]
    [InlineData(106, "score")]
    [InlineData(9, "skull")]
    [InlineData(4, "weight")]
    [InlineData(5, "tusks")]
    [InlineData(39, "sheep")]
    [InlineData(19, "cic")]
    [InlineData(18, "reindeer")]
    public void ASheetAnOlderLauncherDidNotHaveComesAsNoSheetToIt(int species, string kind)
    {
        var c = Cases.Cast<JsonObject>().First(x => (int)x["species"]! == species);
        var data = Scoring.SheetData(species, c["features"], c["weight"]);
        Assert.Equal("antler", (string)data["kind"]!);
        Assert.Empty(data["rows"]!.AsArray());
        Assert.Empty(data["facts"]!.AsArray());
        Assert.Empty(data["sums"]!.AsArray());
        Assert.Empty(data["abnormal"]!.AsArray());
        Assert.Equal(kind, (string)data["worked"]!["kind"]!);
        Assert.NotEmpty(data["worked"]!["rows"]!.AsArray());
    }

    // the typical deer are what an older launcher knows: their sheet stays kind "score" at the top
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(6)]
    public void ATypicalDeerSheetStaysAsAnOlderLauncherReadsIt(int species)
    {
        var c = Cases.Cast<JsonObject>().First(x => (int)x["species"]! == species);
        var data = Scoring.SheetData(species, c["features"]);
        Assert.Equal("score", (string)data["kind"]!);
        Assert.Null(data["worked"]);
        Assert.NotEmpty(data["rows"]!.AsArray());
    }

    // E is rounded like every value of the sheet (5.3149999999999995 would be on the wire)
    [Fact]
    public void EIsRounded()
    {
        var side = O("""{"f": 400, "h": [85, 80, 75, 70], "g": [[100, 0], [120, 1], [110, 2]], "e": [45, 33, 21, 13, 7]}""");
        var sheet = Worked(Scoring.SheetData(106, new JsonObject { ["c"] = 600, ["b"] = 550, ["d"] = 450, ["right"] = side, ["left"] = side.DeepClone() }));
        var e = (double)Item(sheet["sums"]!.AsArray(), "score_deer_add_abnormal")["value"]!;
        Assert.Equal(Math.Round(e, 4), e);
    }

    // an elk or a non-typical rack with more abnormal points than the original's rows keeps them all, so the sheet adds up to the score
    [Fact]
    public void AbnormalPointsBeyondTheOriginalsRowsAreKept()
    {
        JsonObject Side(int abnormal) => (JsonObject)JsonNode.Parse($$"""{"f": 900, "h": [150, 150, 140, 130], "g": [[300, 1], [300, 2]], "e": [{{string.Join(", ", Enumerable.Repeat(100, abnormal))}}]}""")!;
        var elk = Worked(Scoring.SheetData(3, new JsonObject { ["c"] = 1000, ["b"] = 900, ["d"] = 800, ["right"] = Side(3), ["left"] = Side(0) }));
        Assert.Equal(3, elk["abnormal"]!.AsArray().Count);
        Assert.Equal(2, elk["crown"]!.AsArray().Count);
        Assert.Equal(11.811, (double)Item(elk["rows"]!.AsArray(), "score_deer_e")["c"]!, 4);  // 3 x 3.937 in
    }

    // the original's sheet subtracts the difference of the point counts too, which the score never does: the reindeer's sheet adds up to the score when the antlers have a different number of points
    [Fact]
    public void TheReindeersPointCountsAreNotSubtracted()
    {
        JsonObject Side(int points) => (JsonObject)JsonNode.Parse($$"""{"pts": {{points}}, "bpts": 2, "mb": 1000, "bp": 200, "bez": 170, "rp": 70, "stp": 200, "tp": 230, "bpw": 100, "tpw": 170, "c1": 105, "c2": 95, "c3": 100, "c4": 115}""")!;
        var features = new JsonObject { ["g"] = 980, ["s"] = 800, ["t"] = 850, ["w"] = 100000, ["sc"] = 800, ["right"] = Side(14), ["left"] = Side(11) };
        var sheet = (JsonObject)Scoring.SheetData(18, features)["worked"]!;
        var rows = sheet["rows"]!.AsArray();
        Assert.Null(rows[0]!["c"]);
        Assert.Equal(0.0, D(Item(sheet["sums"]!.AsArray(), "score_subtract_column_three")["value"]));  // both antlers are alike but for the points
        Same(D(Scoring.Score(18, features, null, null).Score), Item(sheet["sums"]!.AsArray(), "score_final_score")["value"], "the final score is the trophy score");
    }

    // a sow has no tusks: no worked sheet at all, neither at the top level nor in `worked`
    [Fact]
    public void ASowHasNoSheet()
    {
        var data = Scoring.SheetData(5, new JsonArray(), JsonValue.Create(98000));
        Assert.Equal("antler", (string)data["kind"]!);
        Assert.Null(data["worked"]);
        Assert.Empty(data["rows"]!.AsArray());
    }

    // the weight sheets print the score's pounds (grams / 453.59237), which the original's factor (x 0.00220462262) gives 0.0001 less for this weight: the sheet follows the trophy score
    [Fact]
    public void TheWeightIsThePoundsOfTheScoreNotTheOriginalsFactor()
    {
        var sheet = Worked(Scoring.SheetData(4, new JsonArray(), JsonValue.Create(14137)));
        Assert.Equal(31.1668, (double)sheet["rows"]![0]!["c"]!);
        Assert.Equal(31.1668, D(Scoring.Score(4, new JsonArray(), JsonValue.Create(14137), null).Score));
        Assert.Equal(31.1667, Math.Round(14137 * 0.00220462262, 4));  // what the original's sheet prints
    }
}
