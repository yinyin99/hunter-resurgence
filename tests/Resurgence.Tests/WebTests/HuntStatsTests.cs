using Bunit;
using Resurgence.Services;
using Resurgence.Ui.Components;

namespace Resurgence.Tests.WebTests;

/// <summary>The hunt page's blocks: every section shows with its own empty text, a kill is a block of its facts, and the start is named as the original names it.</summary>
public sealed class HuntStatsTests : UiContext
{
    static readonly DateTime Start = new(2026, 10, 22, 11, 16, 0, DateTimeKind.Utc);

    static Expedition Hunt(string lodge = "Lodge B", bool unknown = false, params Kill[] kills) => new(7, "Reserve A", lodge, Start, Start.AddMinutes(30), [], [], [], [], 0, 1800, [], kills, unknown);

    IRenderedComponent<HuntStats> Show(Expedition hunt) => Render<HuntStats>(p => p.Add(x => x.Hunt, hunt).Add(x => x.Handle, "h"));

    [Fact]
    public void ACollectableAnAchievementAndAnAntlerSectionShowEmptyWithTheirOwnText()
    {
        var text = Show(Hunt()).Markup;
        Assert.Contains("No collectables collected during this expedition.", text);
        Assert.Contains("No achievements taken during this expedition.", text);
        Assert.Contains("No antler collectables collected during this expedition.", text);
    }

    [Fact]
    public void AnAchievementIsARowWithItsIconTitleDescriptionDateAndValue()
    {
        var hunt = Hunt() with { Achievements = [new Achievement("Walker", "Walk 10 km", new DateOnly(2026, 10, 22), "0/7_90", 10), new Achievement("Plain", "No picture", new DateOnly(2026, 10, 22))] };
        var rows = Show(hunt).FindAll("table.achievements tr");
        Assert.Equal("ach-icon-0/7_90", rows[0].QuerySelector(".asset-slot")!.GetAttribute("aria-label"));
        Assert.Equal(["WalkerWalk 10 km", "2026-10-22", "10"], rows[0].QuerySelectorAll("td").Skip(1).Select(c => c.TextContent));
        Assert.Empty(rows[1].QuerySelectorAll(".asset-slot"));
        Assert.Equal("", rows[1].QuerySelector(".val")!.TextContent);
    }

    [Fact]
    public void AKillIsABlockWithItsScoreLinkingToTheSheetAndItsFactsInTheOriginalsOrder()
    {
        var kill = new Kill(5, "Mule Deer", "Rifle A", "Ammo Type 1", 120, 100.5, 86, Start.AddMinutes(20), HarvestValue: 63.5, Shots: 2, WeaponsUsed: ["Rifle A", "Rifle B"]);
        var block = Assert.Single(Show(Hunt(kills: kill)).FindAll("section.kill"));
        Assert.Equal("/profile/h/score/5", block.QuerySelector("header a")!.GetAttribute("href"));
        Assert.Equal("100.5000", block.QuerySelector("header a")!.TextContent);
        Assert.Equal(["Harvest value", "Weight", "Time of Harvest", "Shots Hit", "Range", "Weapons Used"], block.QuerySelectorAll("dt").Select(e => e.TextContent));
        Assert.Equal(["63.5000", "86.000 kg (189.6 lbs)", "2026-10-22 11:36", "2", "120.00m (393.70ft)", "Rifle A, Rifle B"], block.QuerySelectorAll("dd").Select(e => e.TextContent));
    }

    [Fact]
    public void AKillOfAnOlderServerListsItsLastWeaponAndAKillWithoutASheetHasNoLink()
    {
        var kill = new Kill(5, "Mule Deer", "Rifle A", "Ammo Type 1", 120, 100, 85, Start.AddMinutes(20), Sheet: false);
        var block = Assert.Single(Show(Hunt(kills: kill)).FindAll("section.kill"));
        Assert.Equal("Rifle A", block.QuerySelectorAll("dd").Last().TextContent);
        Assert.Empty(block.QuerySelectorAll("header a"));
    }

    [Theory]
    [InlineData("Lodge B", false, "Reserve A - Lodge B")]
    [InlineData("", false, "Reserve A - Tent")]
    [InlineData("", true, "Reserve A - Unknown")]
    public void ALodgeIsItsNameTentWithoutOneAndUnknownForAPlaceTheServerDoesNotList(string lodge, bool unknown, string header) =>
        Assert.Equal(header, Show(Hunt(lodge, unknown)).Find(".where").TextContent);

    [Fact]
    public void AKillOfAnOlderServerHasNoHarvestValueNorShotsRow()
    {
        var kill = new Kill(5, "Mule Deer", "Rifle A", "Ammo Type 1", 120, 100, 85, Start);
        Assert.Equal(["Weight", "Time of Harvest", "Range", "Weapons Used"], Show(Hunt(kills: kill)).FindAll("section.kill dt").Select(e => e.TextContent));
    }
}
