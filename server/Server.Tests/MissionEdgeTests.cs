using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>Mission reports and rule files on the edges: a server without missions, the value a refused condition saw, the words that stop the start, and titles the reader leaves not understood.</summary>
public class MissionEdgeTests : MissionTestBase
{
    const string Title = "Harvest a Test Deer with the Test Carbine";

    [Fact]
    public void AServerWithoutMissionsHasNothingToConfirmRecheckRollBackAuditOrCover()
    {
        state = New("none.db", """{"missions": []}""");
        const string None = "no missions: no recorded catalogue, or a local server";
        Assert.Equal(0, state.ConfirmMissions());
        Assert.Equal([None], state.RecheckMissions());
        Assert.Equal([None], state.RollbackMissions(apply: false));
        Assert.Equal([None], state.AuditMissions(24));
        Assert.Equal([None], state.StuckMissions(14));
        Assert.Equal(["missions: none (no recorded catalogue, or a local server)"], state.MissionCoverage());
    }

    [Fact]
    public void AnAccountThatNeverActivatedAMissionIsSkippedByTheRollbackAndTheStuckReport()
    {
        state = New("fresh.db", Catalogue([Title]));
        state.Clock = () => 1_800_000_000;
        Assert.Equal(0, state.ConfirmMissions());
        Assert.Equal("would reopen 0 objectives in 0 missions; kept: not understood 0 finished objectives (dry run: nothing written, --apply writes)", state.RollbackMissions(apply: false).Last());
        Assert.StartsWith("missions stuck, the last 14 days: 0 objectives listed of 0", Assert.Single(state.StuckMissions(14)));
    }

    // a rule whose one condition every harvest breaks: the stuck report names what the harvests had there
    [Theory]
    [InlineData("ammunition: Test Round", "Ammo", "Ammo: Test Slug Shells")]
    [InlineData("state: walking", "State", "State: 3")]
    [InlineData("pose: crouching", "Pose", "Pose: 0")]
    [InlineData("stand: tree stand", "Stand", "Stand: 0")]
    [InlineData("no sight", "NoScope", "NoScope: 80")]
    [InlineData("one shot", "OneShot", "OneShot: 2 shots")]
    [InlineData("organs, one of: brain", "Organ", "Organ: 6")]
    [InlineData("reserve: Test Reserve", "Reserve", "Reserve: none")]
    [InlineData("named animal, no place", "Named", "Named: 0")]
    public void TheStuckReportNamesWhatTheRefusedConditionSaw(string condition, string label, string seen)
    {
        state = New("seen.db", Catalogue([Title]), rules: Rules(("1/0", "harvest; species: Test Deer; " + condition)));
        state.Clock = () => 1_800_000_000;
        ActivateAll();
        for (var i = 1; i <= 5; i++)
            Hb(Shot(i, ammunition: 53, scope: 80, hits: 2));
        var report = state.StuckMissions(14);
        Assert.True(report.Any(l => l.Contains($"| {label} 5/5 | {seen} (5)", StringComparison.Ordinal)), string.Join("\n", report));
    }

    [Fact]
    public void AnAmmunitionTheSpeciesDoesNotPermitIsWhatAPermittedConditionSaw()
    {
        state = New("permitted.db", Catalogue([Title]), permitted: [52], rules: Rules(("1/0", "harvest; species: Test Deer; permitted")));
        state.Clock = () => 1_800_000_000;
        ActivateAll();
        for (var i = 1; i <= 5; i++)
            Hb(Shot(i, ammunition: 53));
        Assert.Contains(state.StuckMissions(14), l => l.Contains("| Permitted 5/5 | Permitted: not permitted (5)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("ordered", "the rule has no kind")]
    [InlineData("harvest; weapon: Test Carbine; weapon barrels: Test Carbine", "a barrel is \"<weapon> = <ammunition>, ...\"")]
    [InlineData("harvest; distance:  m", "a bound is >=, >, <= or < and a number")]
    [InlineData("harvest; distance: =5 m", "\"=5\" is no bound")]
    [InlineData("track; clues: any", "clues are \"clues: <kinds, or any> x<count>\"")]
    [InlineData("track; clues: any x0", "clues are \"clues: <kinds, or any> x<count>\"")]
    public void MoreBadRuleEntriesStopTheStartWithTheirKey(string rule, string says) =>
        Assert.StartsWith($"mission_rules.json \"1/0\": {says}", Assert.Throws<InvalidDataException>(() => New("bad.db", Catalogue([Title]), rules: Rules(("1/0", rule)))).Message);

    [Fact]
    public void ANamedAnimalWithNoPlaceIsARuleTheFileCanWriteAndTheReportPrintsBack()
    {
        state = New("named.db", Catalogue([Title]), rules: Rules(("1/0", "harvest; named animal, no place")));
        Assert.Contains(state.MissionCoverage(rules: true), l => l.EndsWith("=> harvest; named animal, no place", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Locate a Test Deer")]
    [InlineData("Harvest a Test Deer within 5 minutes")]
    [InlineData("Harvest a Test Deer. No other vital organs or bones should be hit")]
    [InlineData("Harvest a Test Deer with an unknown sight")]
    public void ATitleWhoseWordsTheReaderCannotPlaceIsNotUnderstood(string title)
    {
        state = New("words.db", Catalogue([title]));
        Assert.Contains("understood: 0, not understood: 1 (never met until a version reads them)", state.MissionCoverage());
    }

    [Fact]
    public void AnAmmunitionWithVariantsIsPrintedWithItsVariantUnlessTheRuleHoldsAllOfThem()
    {
        string[] shells = ["""{"id": 75, "name": "Test Variant Shell", "variationname": "Red", "cat": 3}""", """{"id": 76, "name": "Test Variant Shell", "variationname": "Blue", "cat": 3}"""];
        state = New("variants.db", Catalogue([Title, Title]), items: shells,
            rules: Rules(("1/0", "harvest; species: Test Deer; ammunition: Test Variant Shell (Red)"), ("2/0", "harvest; species: Test Deer; ammunition: Test Variant Shell")));
        var lines = state.MissionCoverage(rules: true).ToList();
        Assert.Contains(lines, l => l.EndsWith("=> harvest; species: Test Deer; ammunition: Test Variant Shell (Red)", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.EndsWith("=> harvest; species: Test Deer; ammunition: Test Variant Shell", StringComparison.Ordinal));
    }

    [Fact]
    public void AnAccountWithAnActiveMissionAndNothingToFinishIsNotInTheRecheck()
    {
        state = New("quiet.db", Catalogue([Title]));
        ActivateAll();
        Assert.Equal("would finish 0 objectives in 0 accounts, complete 0 missions and pay 0 gm$ and 0 em$; would reopen 0 (the start never reopens); dry run: nothing written", state.RecheckMissions().Last());
    }

    [Theory]
    [InlineData("Harvest a Test Deer with a pistol")]
    [InlineData("Harvest a Test Deer with a revolver")]
    public void APistolOrRevolverIsAHandgunWhoseNameSaysSo(string title)
    {
        state = New("pistol.db", Catalogue([title], extra: ""));
        Assert.Contains("understood: 1, not understood: 0 (never met until a version reads them)", state.MissionCoverage());
    }
}
