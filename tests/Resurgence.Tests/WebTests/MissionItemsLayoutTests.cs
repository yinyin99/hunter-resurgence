using Bunit;
using Resurgence.Ui.Pages;

namespace Resurgence.Tests.WebTests;

/// <summary>The markup the mission items page's layouts hang on, wide (the website at 1920 x 1080) and narrow (the launcher's 1280 x 760): the same blocks, in the same order, that the style sheets
/// arrange. A component test draws no style, so what they do on screen is checked in a browser at 1920, 1500, 1499, 1280 and 2400 px (PR #1413).</summary>
public sealed class MissionItemsLayoutTests : UiContext
{
    [Fact]
    public void ThePageMarksItselfWideAndTheItemsThePacksAndThePanelAreThreeBlocksOfTheTool()
    {
        var cut = Render<MissionItems>();

        Assert.Contains("page-wide", cut.Find("div.page-min").ClassList);  // the shell widens its column for it
        var blocks = cut.Find(".tool").Children;
        Assert.Equal(["SECTION.items", "SECTION.packs", "ASIDE.panel"], blocks.Select(b => $"{b.TagName}.{b.ClassName}"));
    }

    [Fact]
    public void ThePanelHoldsTheReservesTheKeyAndTheAgendaAndThePacksHoldNoneOfThem()
    {
        var cut = Render<MissionItems>();
        var panel = cut.Find(".tool > .panel");
        var packs = cut.Find(".tool > .packs");
        Assert.NotNull(panel.QuerySelector("fieldset.reserves"));
        Assert.NotNull(panel.QuerySelector(".key"));
        panel.QuerySelector("button[aria-expanded]")!.Click();
        Assert.NotNull(cut.Find(".tool > .panel .agenda"));  // the agenda opens in the panel, under its button
        Assert.Null(packs.QuerySelector(".reserves, .key, .agenda"));
        Assert.NotNull(packs.QuerySelector(".pack .boxes"));  // the packs are the grid of boxes
    }
}
