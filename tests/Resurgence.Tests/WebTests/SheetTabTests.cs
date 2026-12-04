using System.Reflection;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Ui;
using Resurgence.Ui.Components;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

/// <summary>The score sheet's map and trophy shot, on the mock's two sheets: the typical one has three hits on reserve 2 and a trophy shot, the antler one has neither.</summary>
public sealed class SheetTabTests : UiContext
{
    IRenderedComponent<SheetTab> Sheet(string kind, long id) =>
        Render<SheetTab>(p => p.Add(s => s.Handle, "Hunter01").Add(s => s.Kind, kind).Add(s => s.Id, id));

    /// <summary>The mock's profile service with the typical sheet changed by the test.</summary>
    public class Changed : DispatchProxy
    {
        public IProfileService Inner = null!;
        public ScoreSheet? Sheet;
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.Name == nameof(IProfileService.SheetAsync) ? Task.FromResult(Sheet) : method.Invoke(Inner, args);
    }

    Changed? changed;

    IRenderedComponent<SheetTab> Sheet(Func<ScoreSheet, ScoreSheet> change, TimeZoneInfo? zone = null)
    {
        // one service for the whole test (a context takes no new registration once a component was rendered): each call changes its sheet
        if (changed is null)
        {
            var proxy = DispatchProxy.Create<IProfileService, Changed>();
            changed = (Changed)(object)proxy;
            changed.Inner = new Resurgence.Services.Mocks.MockProfileService();
            Services.AddSingleton(proxy);
        }
        changed.Sheet = change(changed.Inner.SheetAsync("Hunter01", "score", 100000060).Result!);
        return Render<SheetTab>(p =>
        {
            p.Add(s => s.Handle, "Hunter01").Add(s => s.Kind, "score").Add(s => s.Id, 100000060);
            if (zone is not null) p.AddCascadingValue("Zone", zone);
        });
    }

    static string[] Row(AngleSharp.Dom.IElement tr) => [.. tr.QuerySelectorAll("td").Select(td => td.TextContent)];

    // a row for each hit: the weapon, scope and ammunition each used, "None" for a hit with no scope, the distance in both units
    [Fact]
    public void TheShotsTableHasARowForEveryHit()
    {
        var rows = Sheet("score", 100000060).FindAll("table.shot tbody tr");
        Assert.Equal(3, rows.Count);
        Assert.Equal(["1", "Hunter01", "Rifle B", "None", "Ammo Type 2", "58.250 m (191.1 ft)", "Walking", "Body (Heart)", "Standing", "None"], Row(rows[0]));
        Assert.Equal(["3", "Hunter01", "Rifle A", "Scope A", "Ammo Type 1", "60.000 m (196.9 ft)", "Idle", "Body (Right Lung, Shoulder Blade)", "Prone", "None"], Row(rows[2]));
    }

    // a server that sends no rows of the shots table (an older one): the last hit's facts are its one row
    [Fact]
    public void WithoutShotRowsTheLastHitIsTheOneRow()
    {
        var rows = Sheet(s => s with { ShotRows = null, Shots = 1, Weapon = "Rifle A", Scope = true, Ammo = "Ammo Type 1", DistanceM = 60, State = "Idle", BodyPart = "Body", Stance = "Prone", Platform = "None" }).FindAll("table.shot tbody tr");
        Assert.Equal(["1", "Hunter01", "Rifle A", "✓", "Ammo Type 1", "60.000 m (196.9 ft)", "Idle", "Body", "Prone", "None"], Row(Assert.Single(rows)));
        Assert.Empty(Sheet(s => s with { ShotRows = null, Shots = 0 }).FindAll("table.shot tbody tr"));
    }

    // the Boone and Crockett logo for the species of the original's list, the game's for the others
    [Theory]
    [InlineData("Mule Deer (Typical)", "sheet-logo-bc")]
    [InlineData("Water Buffalo", "sheet-logo-bc")]
    [InlineData("Axis Deer", "sheet-logo")]
    [InlineData("Red Fox", "sheet-logo")]
    public void TheLogoFollowsTheSpecies(string species, string slot) =>
        Assert.Equal(slot, Sheet(s => s with { Species = species }).Find(".logo .asset-slot:not(.medal)").GetAttribute("aria-label"));

    // the trophy score says why there is none; the worked sheet gives way to the notice
    [Theory]
    [InlineData(true, true, "Trophy score: 195.0000", false)]
    [InlineData(true, false, "Trophy score: N/A", true)]
    [InlineData(false, false, "Trophy score: Disqualified", true)]
    [InlineData(false, true, "Trophy score: Disqualified", false)]
    public void ADisqualifiedKillAndOneWithNoScoreSayWhatTheyAre(bool ethical, bool hasScore, string text, bool noData)
    {
        var cut = Sheet(s => s with { Ethical = ethical, HasScore = hasScore });
        Assert.Contains(text, cut.Find(".aside p").TextContent);
        Assert.Equal(noData ? ["No data available"] : [], cut.FindAll(".no-data h3").Select(h => h.TextContent));
        Assert.Equal(noData ? 0 : 1, cut.FindAll(".guide").Count);
        Assert.Equal(1, cut.FindAll("table.shot").Count);  // the shots stay
    }

    // wound time, integrity and harvest value are printed as the server sent them, not rounded or padded
    [Fact]
    public void TheWoundTimeTheIntegrityAndTheHarvestValueAreAsReceived()
    {
        var cut = Sheet(s => s with { WoundTime = 0, IntegrityExact = 97.532, HarvestValue = 4.5 });
        var info = cut.Find("div.info").TextContent;
        Assert.Contains("Wound time:0", info);
        Assert.Contains("Trophy integrity:97.532%", info);
        Assert.Contains("Harvest value: 4.5", cut.Find(".aside p").TextContent);
        // a server that does not send the exact integrity: the rounded one
        Assert.Contains("Trophy integrity:100%", Sheet(s => s with { IntegrityExact = null }).Find("div.info").TextContent);
        Assert.Contains("Harvest value: N/A", Sheet(s => s with { HarvestValue = null }).Find(".aside p").TextContent);
    }

    // each sponsored item is a cell of the sponsors picture, linked to its store item; a sponsor the picture has no cell for draws none
    [Fact]
    public void ASponsorIsItsCellOfTheSponsorsPictureLinkedToItsItem()
    {
        var cut = Sheet(s => s with { Sponsors = [new(7, "Ammo A", "nosler_logo.jpg"), new(8, "Ammo B", "tenpoint_logo.jpg"), new(9, "Ammo C", "other_logo.jpg")] });
        var cells = cut.FindAll(".sponsors a.sponsor");
        Assert.Equal(["/store/item/7", "/store/item/8"], cells.Select(a => a.GetAttribute("href")));
        Assert.Equal(["Ammo A", "Ammo B"], cells.Select(a => a.GetAttribute("title")));
        Assert.Equal(["width:calc(115 * var(--u))", "width:calc(156 * var(--u))"], cells.Select(a => a.GetAttribute("style")));
        Assert.Equal(["margin-left:calc(-0 * var(--u))", "margin-left:calc(-265 * var(--u))"], cells.Select(a => a.QuerySelector("span")!.GetAttribute("style")));
        Assert.All(cells, a => Assert.Equal("sheet-sponsors", a.QuerySelector(".asset-slot")!.GetAttribute("aria-label")));
        Assert.Empty(Sheet(s => s with { Sponsors = [new(9, "Ammo C", "other_logo.jpg")] }).FindAll(".sponsors"));
        Assert.Single(Sheet(s => s).FindAll(".sponsors a.sponsor"));  // the mock's one sponsor, Nosler
    }

    // the harvest time is on the viewer's clock: UTC without a zone
    [Fact]
    public void TheHarvestTimeIsInTheViewersTimeZone()
    {
        Assert.Contains("2026-10-02 13:42", Sheet(s => s).Find("div.info a").TextContent);
        Assert.Contains("2026-10-02 15:42", Sheet(s => s, TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris")).Find("div.info a").TextContent);
    }

    [Fact]
    public void AKillWithoutAPlaceOrAShotHasNeitherTheMapButtonNorThePicture()
    {
        var cut = Sheet("antler", 100000050);
        Assert.Empty(cut.FindAll("#scoremapbutton"));
        Assert.Empty(cut.FindAll(".trophy"));
        Assert.Empty(cut.FindAll(".mapbox"));
    }

    [Fact]
    public void TheMapButtonOpensAWideMapOfTheReserveWithEveryHitAndItsLine()
    {
        var cut = Sheet("score", 100000060);
        Assert.Empty(cut.FindAll(".mapbox"));  // closed until the button is pressed
        cut.Find("#scoremapbutton").Click();

        // every hit is a numbered hunter dot and an animal dot, joined by a line, at its percent of the picture
        var hunters = cut.FindAll(".dot.hunter");
        Assert.Equal(["1", "2", "3"], hunters.Select(d => d.TextContent));
        Assert.Equal(["left:30%;top:70%", "left:30%;top:70%", "left:34%;top:67%"], hunters.Select(d => d.GetAttribute("style")));
        Assert.Equal(["left:43%;top:58%", "left:44%;top:57%", "left:45%;top:56%"], cut.FindAll(".dot.animal").Select(d => d.GetAttribute("style")));
        Assert.Equal([("34", "67", "45", "56")], cut.FindAll(".lines line").TakeLast(1).Select(l => (l.GetAttribute("x1")!, l.GetAttribute("y1")!, l.GetAttribute("x2")!, l.GetAttribute("y2")!)));
        Assert.Equal(3, cut.FindAll(".lines line").Count);

        // a 16:9 box without a fixed height, opened on the animal of the last hit, zoomed in once
        var map = cut.Find(".mapbox .map");
        Assert.Contains("wide", map.ClassList);
        Assert.Null(map.GetAttribute("style"));
        Assert.Equal("transform:scale(1.5) translate(5%, -6%)", cut.Find(".mapbox .plane").GetAttribute("style")!.Split(';')[0]);

        cut.Find("#scoremapbutton").Click();
        Assert.Empty(cut.FindAll(".mapbox"));
    }

    [Fact]
    public void TheTrophyShotIsAnImageOfTheLinkThatOpensFullSize()
    {
        var cut = Sheet("score", 100000060);
        var photo = cut.Find(".trophy img");
        Assert.StartsWith("data:image/svg+xml", photo.GetAttribute("src"));
        cut.Find(".trophy").Click();
        var modal = Services.GetRequiredService<ModalService>();
        Assert.Equal(typeof(VideoModal), modal.Type);
        Assert.Equal(photo.GetAttribute("src"), ((List<string>)modal.Parameters!["Urls"]!).Single());
    }
}
