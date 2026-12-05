using System.Text.Json.Nodes;
using Resurgence.Server;

namespace Resurgence.Server.Tests;

/// <summary>The items the regular missions ask for (GET /catalog/mission-items, docs/server.md, "Mission items"): every objective that names a weapon, an ammunition or a sight lists it, and nothing the rules do not ask for.
/// Invented catalogue: the fixture's items, 400 and 401 two finishes of one priced weapon, 402 a hidden ammunition, mission 4 an event's own.</summary>
public class MissionItemsTests : MissionTestBase
{
    static readonly string[] Titles =
    [
        "Harvest a Test Deer with the Test Carbine",                                      // 1 a weapon
        "Harvest a Test Deer using Test Round ammunition",                                 // 2 an ammunition
        "Harvest a Test Deer using a rifle mounted with a Test Dot sight",                 // 3 a class and a sight
        "Harvest a Test Deer with the Test Carbine using Test Round ammunition",           // 4 an event's: left out
        "Harvest a Test Deer with any shotgun",                                            // 5 a class: no item
        "Harvest a Test Deer",                                                             // 6 nothing
        "Harvest a Test Deer with the Test Priced Rifle using Test Hidden ammunition",   // 7 a weapon with two finishes and a hidden ammunition
        "Harvest a Test Deer with the Test Carbine or the Test Longbow",                    // 8 two weapons
        "Harvest a Test Deer with the Test Carbine in Test Reserve",                        // 9 a weapon, in a reserve
    ];

    static readonly string[] Extra =
    [
        """{"id": 400, "name": "Test Priced Rifle", "variationname": "Wood", "cat": 1, "subcat": {"id": 0, "name": "Rifles"}, "price": 10, "silver_price": 170}""",
        """{"id": 401, "name": "Test Priced Rifle", "variationname": "Camo", "cat": 1, "subcat": {"id": 0, "name": "Rifles"}, "price": 12, "silver_price": 200}""",
        """{"id": 402, "name": "Test Hidden ammunition", "cat": 3, "hidden": 1, "price": 1}""",
    ];

    // packs: 1, 2 and 5 together, then 6, 7 and the event's 4 apart; 3 is in none; "Test Reserve" is the fixture's reserve 2
    static string WithPacks(string catalogue) => catalogue[..^1] + ", \"mission_groups\": [{\"id\": 10, \"title\": \"Test Pack\", \"missions\": [1, 2, 5]}, {\"id\": 11, \"title\": \"Other Pack\", \"missions\": [7, 4, 6]}]}";

    JsonNode Page(string file, Facts? facts = null)
    {
        state = New(file, WithPacks(Catalogue(Titles, ", \"reserves\": [2]")), items: Extra, facts: facts);
        return state.WebMissionItems()!;
    }

    static string[] Needs(JsonNode page, int mission) =>
        [.. page["missions"]!.AsArray().Where(m => (long)m!["id"]! == mission).SelectMany(m => m!["objectives"]!.AsArray()).SelectMany(o => o!["needs"]!.AsArray())
            .Select(n => $"{n!["kind"]}:{string.Join(",", n["ids"]!.AsArray().Select(i => (long)i!))}")];

    [Fact]
    public void TestEachObjectiveListsTheItemsItsRuleNames()
    {
        var page = Page("items.db", Facts.Parse("""{"format": 1, "events": {"season": {"title": "Season", "missions": [4], "items": [], "creatures": [], "ethical": {"ammo": [52], "species": [1]}}}}"""));
        Assert.Equal(["weapon:50"], Needs(page, 1));
        Assert.Equal(["ammo:52"], Needs(page, 2));
        Assert.Equal(["sight:80"], Needs(page, 3));  // "a rifle" names no weapon
        Assert.Equal([], Needs(page, 4));  // an event's own mission
        Assert.Equal([], Needs(page, 5));
        Assert.Equal([], Needs(page, 6));
        Assert.Equal(["weapon:400,401"], Needs(page, 7));  // the finishes of one name; the hidden ammunition is not an item of the store
        Assert.Equal(["weapon:50,62"], Needs(page, 8));  // either weapon
        // where the objective is to be done and what animal it names: from the rule, for the page's "next objective is in ..."
        string[] Where(long mission) => [.. page["missions"]!.AsArray().Single(m => (long)m!["id"]! == mission)!["objectives"]![0]!["reserves"]!.AsArray().Select(r => (string)r!)];
        Assert.Equal(["Test Reserve"], Where(9));
        Assert.Equal(["Test Reserve"], Where(1));  // the reserve its mission lists applies to its objectives too
        Assert.Equal("Test Deer", (string?)page["missions"]!.AsArray().Single(m => (long)m!["id"]! == 1)!["objectives"]![0]!["species"]);
        Assert.Equal([1L, 2, 3, 5, 6, 7, 8, 9], page["missions"]!.AsArray().Select(m => (long)m!["id"]!));  // every mission but the event's, whether it needs an item or not
        Assert.Equal(["Harvest a Test Deer with any shotgun", "Harvest a Test Deer"], page["missions"]!.AsArray().Where(m => (long)m!["id"]! is 5 or 6).Select(m => (string)m!["objectives"]![0]!["title"]!));
        Assert.Equal([["Test Reserve"]], page["missions"]!.AsArray().Take(1).Select(m => m!["reserves"]!.AsArray().Select(r => (string)r!).ToArray()));
        // the packs in the catalogue's order, their missions in the pack's order, the event's mission left out of its pack
        Assert.Equal(["Test Pack:1,2,5", "Other Pack:7,6"], page["packs"]!.AsArray().Select(p => $"{p!["title"]}:{string.Join(",", p["missions"]!.AsArray().Select(i => (long)i!))}"));
    }

    /// <summary>The same objectives read from the rules' own words (`coverage --rules`): the page lists exactly the weapons, ammunition and sights those name.</summary>
    [Fact]
    public void TestThePageListsWhatTheRulesAskForAndNothingElse()
    {
        var page = Page("rules.db");
        var lines = state.MissionCoverage(rules: true).ToList();
        // the catalogue's ids of the names the rules print; the hidden ammunition is no item of the store
        var ids = new Dictionary<string, long[]> { ["Test Round"] = [52], ["Test Dot"] = [80], ["Test Hidden ammunition"] = [] };
        long[] Named(string names) => [.. names.Split(", ").SelectMany(n => ids[n]).Order()];
        foreach (var mission in Enumerable.Range(1, Titles.Length))
        {
            var rule = lines.Single(l => l.StartsWith($"mission {mission} objective 0: ", StringComparison.Ordinal) && l.Contains(" => ", StringComparison.Ordinal));
            var parts = rule[(rule.IndexOf(" => ", StringComparison.Ordinal) + 4)..].Split("; ");
            var expected = new List<string>();
            if (lines.SingleOrDefault(l => l.StartsWith($"mission {mission} objective 0: ", StringComparison.Ordinal) && !l.Contains(" => ", StringComparison.Ordinal)) is { } weapons
                && weapons.Split(": ", 3) is [_, "named weapon" or "named weapon + class" or "named finish", var list])
                expected.Add("weapon:" + string.Join(",", list.Split("; ").Select(w => long.Parse(w.Split(' ')[0])).Order()));
            expected.AddRange(parts.Where(p => p.StartsWith("ammunition: ", StringComparison.Ordinal)).Select(p => "ammo:" + string.Join(",", Named(p["ammunition: ".Length..]))));
            expected.AddRange(parts.Where(p => p.StartsWith("sight: ", StringComparison.Ordinal)).Select(p => "sight:" + string.Join(",", Named(p["sight: ".Length..]))));
            expected = [.. expected.Where(e => !e.EndsWith(':'))];
            Assert.Equal(expected.Order(), Needs(page, mission).Order());
        }
    }

    [Fact]
    public void TestAMissionPaysItsGmAndEmAndAnItemHasTodaysPricesAndIsListedOnce()
    {
        var page = Page("prices.db");
        Assert.All(page["missions"]!.AsArray(), m => Assert.Equal((10, 0), ((long)m!["gms"]!, (long)m["ems"]!)));  // "10 gm$"
        var items = page["items"]!.AsArray();
        Assert.Equal(items.Count, items.Select(i => (long)i!["id"]!).Distinct().Count());
        var wood = items.Single(i => (long)i!["id"]! == 400)!;
        Assert.Equal(("Test Priced Rifle", "Wood", "weapon", 10L, 170L, true), ((string)wood["name"]!, (string)wood["variant"]!, (string)wood["kind"]!, (long)wood["ems"]!, (long)wood["gms"]!, (bool)wood["buyable"]!));
        Assert.Equal([50L, 52, 62, 80, 400, 401], items.Select(i => (long)i!["id"]!));
    }
}
