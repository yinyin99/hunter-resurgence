using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Ui.Pages;

namespace Resurgence.Tests.WebTests;

/// <summary>The mission items and permitted ammunition pages on the mock's data: the mock player owns the Blue Test Rifle (item 0) and nothing else the missions need.</summary>
public sealed class MissionItemsPageTests : UiContext
{
    static string[] Texts(IEnumerable<AngleSharp.Dom.IElement> list) => [.. list.Select(e => e.TextContent.Trim())];

    [Fact]
    public void TheItemsAreGroupedByKindAndTheOwnedOnesAreMarked()
    {
        var cut = Render<MissionItems>();

        Assert.Equal(["Weapons", "Ammunition", "Sights"], Texts(cut.FindAll("section.box:not(.own) h4")));
        var rifle = cut.FindAll("section.box ul.rows > li").Single(li => li.QuerySelector("button.row")!.TextContent.Contains("Test Rifle"));
        Assert.NotNull(rifle.QuerySelector(".own-mark"));  // the mock player owns it
        Assert.Equal(1, cut.FindAll(".rows .own-mark").Count);  // and nothing else
        Assert.Equal("With the items you own you can do 0 of 6 missions.", cut.Find(".own h4").TextContent);
        Assert.Contains("Test Round", cut.Find(".best").TextContent);  // with the rifle owned the round unlocks the first mission
    }

    [Fact]
    public void AnItemOpensItsMissionsAndAMissionItsItems()
    {
        var cut = Render<MissionItems>();
        cut.FindAll("button.row").Single(b => b.TextContent.Contains("Test Shotgun")).Click();
        Assert.Equal(["Test Boar Hunt", "Test Short Range"], Texts(cut.FindAll("ul.mlist > li > span:first-child")));

        cut.FindAll(".pills button")[1].Click();  // by mission
        cut.FindAll("button.row").Single(b => b.TextContent.Contains("Test Plains Deer 02")).Click();
        Assert.Equal(["Test Rifle", "Test Round", "Test Scope"], Texts(cut.FindAll("ul.needs > li")).Select(t => t.Replace("Owned", "").Trim()).ToArray());
    }

    [Fact]
    public void OnlyTheMissionsThePlayerCanDoCanBeListed()
    {
        var cut = Render<MissionItems>();
        cut.FindAll(".pills button")[1].Click();
        Assert.True(cut.FindAll("section.box button.row").Count > 1);
        cut.Find("#mission-item-doable").Change(true);
        Assert.Empty(cut.FindAll("section.box button.row"));  // the rifle alone does no mission whole
    }

    [Fact]
    public void ThePermittedAmmunitionIsByAnimalOrByAmmunitionAndTheEventHasItsOwnTable()
    {
        Services.AddSingleton<IMissionItemsService>(new Resurgence.Services.Mocks.MockMissionItemsService("missionitems:event"));
        var cut = Render<MissionAmmo>();

        Assert.Equal(2, cut.FindAll("table").Count);  // the event's, then the normal animals'
        Assert.Contains("During Test Event", cut.Find("section.event h4").TextContent);
        var animals = cut.FindAll("section:not(.event) tbody th");
        Assert.Equal(Texts(animals).Alphabetical(t => t).ToArray(), Texts(animals));  // A to Z

        cut.FindAll(".pills button")[1].Click();
        Assert.Equal(["Test Round", "Test Slug Shells", "Test Tracer Arrows"], Texts(cut.FindAll("section:not(.event) tbody th")));
    }
}
