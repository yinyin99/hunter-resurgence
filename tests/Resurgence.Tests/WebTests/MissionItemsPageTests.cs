using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui.Pages;

namespace Resurgence.Tests.WebTests;

/// <summary>The mission items tool and the permitted ammunition tool on the mock's data: the mock player owns the Blue Test Rifle (item 0) and nothing else the missions need; its packs are Test Deer, Boar, Fox, Duck and Bear.</summary>
public sealed class MissionItemsPageTests : UiContext
{
    static string[] Texts(IEnumerable<AngleSharp.Dom.IElement> list) => [.. list.Select(e => e.TextContent.Trim())];

    static AngleSharp.Dom.IElement Item(IRenderedComponent<MissionItems> cut, string name) => cut.FindAll("button.item").Single(b => b.QuerySelector(".name")!.TextContent.Trim().TrimStart('*', ' ').StartsWith(name));

    [Fact]
    public void TheItemsAreListedA_ToZWithTheirUsesAndCostAndTheOwnedOneIsMarked()
    {
        var cut = Render<MissionItems>();

        Assert.Equal(["Test Ball", "Test Carbine", "Test Dot", "Test Longbow", "Test Muzzleloader", "Test Pistol", "Test Revolver", "Test Rifle", "Test Round", "Test Scope", "Test Shotgun", "Test Slug Shells", "Test Tracer Arrows"],
            cut.FindAll("button.item .name").Select(n => n.TextContent.Trim().TrimStart('*', ' ').Replace("Owned", "")));
        var rifle = Item(cut, "Test Rifle");
        Assert.Contains("owned", rifle.ClassList);
        Assert.True(rifle.HasAttribute("disabled"));  // owned: nothing to try
        Assert.Equal(["5", "20400", "0"], rifle.QuerySelectorAll(".num").Select(n => n.TextContent.Trim()));  // uses (Test Deer 02 to 05 and Test Bear 04), cost, earns
    }

    [Fact]
    public void ClickingAnItemTriesItAndTheSummaryFollows()
    {
        var cut = Render<MissionItems>();
        Assert.Equal("Select Essentials", cut.Find(".summary .btn").TextContent.Trim());
        Assert.Equal("0", cut.Find(".summary b").TextContent);

        Item(cut, "Test Round").Click();

        Assert.Contains("bought", Item(cut, "Test Round").ClassList);
        Assert.Equal("510", cut.Find(".summary b").TextContent);  // its gm$ price
        Assert.Equal("Reset Items", cut.Find(".summary .btn").TextContent.Trim());
        cut.Find(".summary .btn").Click();
        Assert.Equal("0", cut.Find(".summary b").TextContent);
        Assert.DoesNotContain("bought", Item(cut, "Test Round").ClassList);
    }

    [Fact]
    public void HoveringAnItemMakesTheMissionsThatUseItFlash()
    {
        var cut = Render<MissionItems>();
        Assert.Empty(cut.FindAll("button.box.flash"));

        Item(cut, "Test Longbow").MouseEnter();

        Assert.Equal(2, cut.FindAll("button.box.flash").Count);  // Test Fox 02 and 03
    }

    [Fact]
    public void APackHidesWithoutItsItemsAndComesBack()
    {
        var cut = Render<MissionItems>();
        Assert.Equal(5, cut.FindAll(".pack").Count);
        var before = cut.FindAll("button.item").Count;

        cut.FindAll(".pack").Single(p => p.QuerySelector(".packname span")!.TextContent == "Test Bear").QuerySelector("button.hide")!.Click();

        Assert.Equal(4, cut.FindAll(".pack").Count);
        Assert.Equal(before - 1, cut.FindAll("button.item").Count);  // only Test Bear needed the Muzzleloader
        cut.Find(".hiddenpacks .btn").Click();
        Assert.Equal(5, cut.FindAll(".pack").Count);
        Assert.Equal(before, cut.FindAll("button.item").Count);
    }

    [Fact]
    public void ClickingAMissionOpensItsObjectivesWithTheItemsItNeedsAndTheReserveOutlinesTheMissionsThere()
    {
        var cut = Render<MissionItems>();
        var five = cut.FindAll("button.box").Single(b => b.GetAttribute("aria-label")!.StartsWith("Test Deer 05"));
        Assert.Contains("partlylocked", five.ClassList);  // it has the rifle, not the round or the scope

        five.Click();

        Assert.Contains("Test Rifle", cut.Find(".mtip").TextContent);
        Assert.Contains("Test Scope", cut.Find(".mtip .need:last-child").TextContent);
        cut.FindAll(".reserves input[type=radio]").Single(r => r.ParentElement!.TextContent.Contains("Reserve 04")).Change(true);
        Assert.Equal(5, cut.FindAll("button.box.outline").Count);  // Boar 05, Duck 01 to 04
    }

    [Fact]
    public void ThePermittedAmmunitionShowsTheAnimalsTheirReservesAndAmmunitionAndTheEventsList()
    {
        Services.AddSingleton<IMissionItemsService>(new MockMissionItemsService("missionitems:event"));
        var cut = Render<MissionAmmo>();

        Assert.Equal(["Test Event"], cut.FindAll(".modes label").Skip(1).Select(l => l.TextContent.Trim().Replace("During ", "")));
        var animals = Texts(cut.FindAll("button.animal > span:last-child"));
        Assert.Equal(animals.Alphabetical(t => t).ToArray(), animals);  // A to Z
        Assert.Equal(["Reserve 01", "Reserve 02", "Reserve 03", "Reserve 04"], Texts(cut.FindAll("button.reserve > span:last-child")));

        cut.FindAll("button.animal").Single(b => b.TextContent.Contains("Feral Hog")).MouseEnter();
        var tip = cut.Find(".animals .tip").TextContent;
        Assert.Contains("Reserve 02, Reserve 03", tip);
        Assert.Contains("Test Round, Test Slug Shells", tip);

        cut.FindAll(".modes input")[1].Change(true);  // the event's list: its two animals only
        Assert.Equal(2, cut.FindAll("button.animal").Count);
    }

    [Fact]
    public void AnAmmunitionOutlinesItsAnimalsAndTheClearButtonDropsTheSelection()
    {
        var cut = Render<MissionAmmo>();
        cut.FindAll("button.ammoitem").Single(b => b.TextContent == "Test Slug Shells").MouseEnter();
        Assert.Equal(["Feral Hog", "Grey Wolf", "Mallard", "Turkey"], Texts(cut.FindAll("button.animal.lit > span:last-child")).Order().ToArray());

        cut.FindAll("button.ammoitem").Single(b => b.TextContent == "Test Round").Click();
        Assert.NotEmpty(cut.FindAll("button.animal.inammo"));
        cut.Find("button.clear").Click();
        Assert.Empty(cut.FindAll("button.animal.inammo"));
    }
}
