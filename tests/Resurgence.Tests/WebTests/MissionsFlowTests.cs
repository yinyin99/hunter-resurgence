using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui.Pages;

namespace Resurgence.Tests.WebTests;

public sealed class MissionsFlowTests : UiPageContext
{
    ServiceSpy<IMissionsService>? spy;

    void Missions() => Services.AddSingleton(ServiceSpy<IMissionsService>.Wrap(new MockMissionsService(), out spy));

    // the section headings of the page, in order: favourites (a heading with the hide box), active, available, packs
    static IReadOnlyList<string> Sections(IRenderedComponent<Missions> cut) => cut.FindAll("section.box:not(.filters) > h4").Select(h => h.TextContent.Trim()).ToList();

    [Fact]
    public void TheBlockFilterShowsOnlyTheChosenSectionAndKeepsItsOptions()
    {
        Missions();
        var cut = Render<Missions>();
        Assert.Equal(4, Sections(cut).Count);

        cut.Find("#block_id").Change("active");
        Assert.Single(cut.FindAll("section.box:not(.filters)"));
        Assert.StartsWith(T("Mis.Active"), Sections(cut)[0]);
        Assert.Single(cut.FindAll("section.box:not(.filters) ul.rows > li"));

        cut.Find("#block_id").Change("favourite");
        Assert.Equal(T("Mis.NoFavourites"), cut.Find("p.notice").TextContent);

        cut.Find("#block_id").Change("packs");
        Assert.Equal(71, cut.FindAll("li[data-pack]").Count);

        cut.Find("#block_id").Change("available");
        Assert.Equal(19, cut.FindAll("section.box:not(.filters) ul.rows > li").Count);
    }

    [Fact]
    public void SearchingNarrowsTheListsOnTheFilterButtonOnly()
    {
        Missions();
        var cut = Render<Missions>();

        cut.Find("#mission-search").Input("Mission 07");
        Assert.Equal(1 + 19, cut.FindAll("section.box:not(.filters) ul.rows:not(.packs) > li").Count); // typing alone changes nothing
        cut.Find("form").Submit();

        var rows = cut.FindAll("section.box:not(.filters) ul.rows:not(.packs) > li").Select(li => li.QuerySelector("button.row")!.TextContent).ToList();
        Assert.Equal(["Available Mission 07"], rows);
        Assert.Equal([T("Mis.NoFavourites"), T("Mis.NoActive")], cut.FindAll("p.notice").Select(p => p.TextContent));

        cut.Find("#mission-search").Input("no such mission anywhere");
        cut.Find("form").Submit();
        Assert.Equal([T("Mis.NoFavourites"), T("Mis.NoActive"), T("Mis.NoAvailable")], cut.FindAll("p.notice").Select(p => p.TextContent));
        Assert.Empty(cut.FindAll("li[data-pack]"));
    }

    [Fact]
    public void ActivatingOneMissionMovesItToTheActiveList()
    {
        Missions();
        var cut = Render<Missions>();
        var available = cut.FindAll("section.box").Single(b => b.QuerySelector("h4")!.TextContent.StartsWith(T("Mis.Available")));
        available.QuerySelector("button.row")!.Click();

        cut.Find(".more button.btn-primary").Click();

        Assert.Contains(spy!.Calls, c => c.StartsWith("ActivateAsync(") && c != "ActivateAsync(0)");
        Assert.Contains("(2)", cut.FindAll("section.box:not(.filters) > h4")[1].TextContent);
        Assert.Contains("(18)", cut.FindAll("section.box:not(.filters) > h4")[2].TextContent);
    }

    [Fact]
    public void ActivateAllActivatesEveryAvailableMission()
    {
        Missions();
        var cut = Render<Missions>();

        cut.Find("button.all").Click();

        Assert.Contains("ActivateAsync(0)", spy!.Calls);
        Assert.Equal(T("Mis.NoAvailable"), cut.FindAll("p.notice")[^1].TextContent);
        Assert.Contains("(20)", cut.FindAll("section.box:not(.filters) > h4")[1].TextContent);
    }

    [Fact]
    public void ARefusedActivationOpensAnAlertAndStillReadsTheListsAgain()
    {
        Missions();
        spy!.Replace[nameof(IMissionsService.ActivateAsync)] = _ => Task.FromResult(Result.Fail("x"));
        var cut = Render<Missions>();
        var reads = spy.Calls.Count(c => c.StartsWith("RegularAsync"));

        cut.Find("button.all").Click();

        Assert.Equal(T("Mis.Failed"), AlertText);
        Assert.Equal(reads + 1, spy.Calls.Count(c => c.StartsWith("RegularAsync")));
    }

    [Fact]
    public void TheStarMakesAPackAFavouriteAndTheFavouritesListShowsIt()
    {
        Missions();
        var cut = Render<Missions>();
        var star = cut.Find("li[data-pack] button.star");
        Assert.Equal("false", star.GetAttribute("aria-pressed"));
        var id = cut.Find("li[data-pack]").GetAttribute("data-pack");

        star.Click();

        Assert.Contains($"SetFavouriteAsync({id}, True)", spy!.Calls);
        var favourites = cut.Find("section.box h4:has(.aside) ~ ul.rows");
        Assert.Single(favourites.QuerySelectorAll("li[data-pack]"));
        Assert.Equal("true", favourites.QuerySelector("button.star")!.GetAttribute("aria-pressed"));

        favourites.QuerySelector("button.star")!.Click();
        Assert.Contains($"SetFavouriteAsync({id}, False)", spy.Calls);
        Assert.Equal(T("Mis.NoFavourites"), cut.Find("p.notice").TextContent);
    }

    [Fact]
    public void TheThreeSwitchesSaveTheirSettings()
    {
        Missions();
        var cut = Render<Missions>();

        cut.Find("#auto-activate").Change(true);
        cut.Find("#activate-only-favourite").Change(true);
        cut.Find("#mission_favourite_hide").Change(true);

        Assert.Contains("SetAutomaticAsync(auto, True)", spy!.Calls);
        Assert.Contains("SetAutomaticAsync(onlyfavourite, True)", spy.Calls);
        Assert.Contains("SetHideCompletedFavouriteAsync(True)", spy.Calls);
        // turning one automatic setting on turned the other one off
        Assert.False(cut.Find("#auto-activate").HasAttribute("checked"));
        Assert.True(cut.Find("#activate-only-favourite").HasAttribute("checked"));
        Assert.True(cut.Find("#mission_favourite_hide").HasAttribute("checked"));
    }

    [Fact]
    public void ClickingASectionHeadingFoldsItsList()
    {
        Missions();
        var cut = Render<Missions>();
        var active = cut.FindAll("section.box:not(.filters)")[1];
        Assert.NotEmpty(active.QuerySelectorAll("ul.rows"));

        active.QuerySelector("h4")!.Click();
        Assert.Empty(cut.FindAll("section.box:not(.filters)")[1].QuerySelectorAll("ul.rows"));
        cut.FindAll("section.box:not(.filters)")[1].QuerySelector("h4")!.Click();
        Assert.NotEmpty(cut.FindAll("section.box:not(.filters)")[1].QuerySelectorAll("ul.rows"));
    }
}
