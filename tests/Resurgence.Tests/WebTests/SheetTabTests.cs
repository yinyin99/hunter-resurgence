using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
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
        Assert.Equal(slot, Assert.Single(Sheet(s => s with { Species = species }).FindAll(".logo .asset-slot")).GetAttribute("aria-label"));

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
        Assert.Equal(noData ? ["No data available for this scoresheet"] : [], cut.FindAll(".no-data h3").Select(h => h.TextContent));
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

    // a shed antler's short sheet: species, type, score, harvest time linking to its hunt, the hunter; no tines table and no shots
    [Fact]
    public void AShedAntlerHasAShortSheetWithItsHuntLinkedAndNoTinesTable()
    {
        var cut = Sheet("antler", 200000002);  // the antler of the hunt two before the latest: a Mule Deer (Non-Typical), a pair
        Assert.Equal("Mule Deer (Non-Typical)", cut.Find(".species").TextContent);
        Assert.Equal("animal-mule_deer-male-common", cut.Find(".guide .asset-slot").GetAttribute("aria-label"));
        Assert.Equal(["Double Antlers", "2026-10-21 17:27", "Hunter01"], cut.FindAll("div.info dd").Select(dd => dd.TextContent));
        Assert.Equal("/profile/Hunter01/expedition/100000098", cut.Find("div.info a").GetAttribute("href"));
        Assert.Equal("Trophy score: 40.5000", cut.Find(".aside b").TextContent);
        Assert.Empty(cut.FindAll("table"));
    }

    // a pickup time the server did not know (0) is no 1970: the row keeps its link to the hunt and says "--"
    [Fact]
    public void AShedAntlerWithNoKnownTimeShowsNoDate()
    {
        var cut = Sheet(s => s with { Kind = "shed", When = DateTime.UnixEpoch, ExpeditionId = 12, Define = "", Double = false });
        Assert.DoesNotContain("1970", cut.Markup);
        Assert.Equal("--", cut.Find("div.info a").TextContent);
        Assert.Equal("/profile/Hunter01/expedition/12", cut.Find("div.info a").GetAttribute("href"));
    }

    [Fact]
    public void AKillWithoutAPlaceOrAShotHasNeitherTheMapButtonNorThePicture()
    {
        var cut = Sheet("score", 100000050);
        Assert.Empty(cut.FindAll("#scoremapbutton"));
        Assert.Empty(cut.FindAll(".trophy"));
        Assert.Empty(cut.FindAll(".mapbox"));
    }

    // the map's plane is laid out at its zoom, not scaled by a transform: what sits on it and grew with the zoom (the numbered hit dots) says so itself, from the plane's --s
    [Fact]
    public void TheHitDotsGrowWithTheMapsZoom()
    {
        var cut = Sheet("score", 100000060);
        cut.Find("#scoremapbutton").Click();
        Assert.StartsWith("--s:1.5;", cut.Find(".mapbox .plane").GetAttribute("style"));
        var rule = Regex.Match(File.ReadAllText(Repo.Path("src", "Ui", "Components", "SheetTab.razor.css")), @"^\.dot \{[^}]*\}", RegexOptions.Multiline).Value;
        Assert.Contains("translate(-50%, -50%) scale(var(--s, 1))", rule);  // centred on its place, then as big as the zoom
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
        Assert.Equal("--s:1.5;--x:5%;--y:-6%", string.Join(';', cut.Find(".mapbox .plane").GetAttribute("style")!.Split(';')[..3]));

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

    /// <summary>Renders in French: the texts are the resx of the labels' keys.</summary>
    T InFrench<T>(Func<T> render)
    {
        var old = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr");
        try { return render(); }
        finally { CultureInfo.CurrentUICulture = old; }
    }

    // every label the sheet prints is the viewer's language: the table heads, a hit's state, body part with its organs, stance and platform, the worked sheet's labels, the type, the summary and the map button
    [Fact]
    public void TheLabelsAreInTheViewersLanguage()
    {
        var cut = InFrench(() => Sheet(s => s));
        Assert.Equal(["#", "Chasseur :", "Arme", "Lunette", "Munitions", "Distance de tir", "État de l'animal", "Partie du corps", "Posture", "Plate-forme"], cut.FindAll("table.shot thead th").Select(th => th.TextContent));
        var rows = cut.FindAll("table.shot tbody tr");
        Assert.Equal(["1", "Hunter01", "Rifle B", "Aucune", "Ammo Type 2", "58.250 m (191.1 ft)", "Marche", "Corps (Cœur)", "Debout", "Aucune"], Row(rows[0]));
        Assert.Equal(["3", "Hunter01", "Rifle A", "Scope A", "Ammo Type 1", "60.000 m (196.9 ft)", "Immobile", "Corps (Poumon droit, Omoplate)", "Allongé", "Aucune"], Row(rows[2]));
        Assert.Equal("Pointes anormales", cut.Find("table.abn thead th").TextContent);
        Assert.Equal(["F. Longueur des merrains", "G-1. Longueur de la première pointe (si présente)"], cut.FindAll("table.rows tbody th").Skip(1).Take(2).Select(th => th.TextContent));
        Assert.Equal("Colonne 2", cut.FindAll("table.rows thead th")[1].TextContent);
        Assert.Equal(["Colonne 1", "Colonne 2", "Colonne 3", "Sous-total", "SOUSTRAIRE Colonne 4", "Total"], cut.FindAll("table.sums tbody th").Select(th => th.TextContent));
        Assert.Contains("Commun (M)", cut.Find("div.info").TextContent);
        Assert.Equal("POINTAGE FINAL", cut.Find(".final span").TextContent);
        Assert.Equal("Carte", cut.Find("#scoremapbutton").TextContent);
        Assert.Equal("Photo du trophée", cut.Find(".trophy").GetAttribute("aria-label"));
        Assert.Contains("Disqualifié", InFrench(() => Sheet(s => s with { Ethical = false })).Find(".aside p").TextContent);
        InFrench(() => { cut.Find("#scoremapbutton").Click(); return 0; });  // the map renders when it opens
        Assert.Equal(["Chasseur au tir 1", "Chasseur au tir 2", "Chasseur au tir 3"], cut.FindAll(".dot.hunter").Select(d => d.GetAttribute("aria-label")));
    }

    // a tines sheet's rows keep their number in front of the translated label
    [Fact]
    public void ATinesRowIsItsNumberAndTheTranslatedLabel()
    {
        Assert.Equal(["1. Length of Main Beam", "2.1 Length of Typical Tines T-1"], Sheet("score", 100000050).FindAll("table.rows tbody th").Take(2).Select(th => th.TextContent));
        Assert.Equal(["1. Longueur du merrain", "2.1 Longueur des pointes typiques T-1", "5. Envergure intérieure des merrains"],
            InFrench(() => Sheet("score", 100000050)).FindAll("table.rows tbody th").Where((_, i) => i is 0 or 1 or 6).Select(th => th.TextContent));
    }

    // a label without a key (an older server) or with one this build has no text for stays the English the server sent
    [Fact]
    public void ALabelWithoutAKnownKeyStaysEnglish()
    {
        var cut = InFrench(() => Sheet(s => s with
        {
            Rows = [new("F. Main beam length", 22.0, 24.0, 2.0), new("G-8", 1, 1, 0, null), new("H-9. Something new", 1, 1, 0, "score_deer_h9")],
            Facts = [new("B. Tip-to-tip spread", 20.0, "no_such_key")],
            ShotRows = [new(1, "Rifle", "", "Ammo", 60, "Idle", "Body (Heart)", "Prone", "None", "animal_state_new", ["animal_body_part_body"], ["animal_organ_heart"], null, null)],
            Texture = "",
            Type = "Common (M)",
        }));
        Assert.Equal(["F. Main beam length", "G-8", "H-9. Something new"], cut.FindAll("table.rows tbody th").Select(th => th.TextContent));
        Assert.Equal("B. Tip-to-tip spread", cut.Find("table.facts th").TextContent);
        // a state this build does not know, so the English of the server; the stance and platform have no key: their English; the body part follows its keys
        Assert.Equal(["1", "Hunter01", "Rifle", "Aucune", "Ammo", "60.000 m (196.9 ft)", "Idle", "Corps (Cœur)", "Prone", "None"], Row(Assert.Single(cut.FindAll("table.shot tbody tr"))));
        Assert.Contains("Common (M)", cut.Find("div.info").TextContent);  // no texture sent: the server's type
        // a part this build does not know: the whole English cell
        var unknown = InFrench(() => Sheet(s => s with { ShotRows = [new(1, "Rifle", "", "Ammo", 60, "Idle", "Body (Heart)", "Prone", "None", "animal_state_idle", ["animal_body_part_new"], [], "pose_prone", "score_none")] }));
        Assert.Equal("Body (Heart)", Row(Assert.Single(unknown.FindAll("table.shot tbody tr")))[7]);
    }

    // the sheets of the elk, the non-typical rack, the moose and the bison (ids 100000061 to 100000064 of the mock)
    [Fact]
    public void AnElkSheetHasItsCrownPointsAndTheirTotalI()
    {
        var cut = Sheet("score", 100000061);
        var tables = cut.FindAll("table.abn");
        Assert.Equal(["Crown Points", "Abnormal Points"], tables.Select(tb => tb.QuerySelector("thead th")!.TextContent));
        Assert.Equal(["7.8740", "8.2677", "0.0000", "3.5433", "Total I", "19.6850"], tables[0].QuerySelectorAll("tbody td").Select(td => td.TextContent));
        Assert.DoesNotContain("Subtotals", tables[1].TextContent);  // an elk's abnormal points have no subtotals row, only Total E
        Assert.Equal(["Total E", "5.9055"], tables[1].QuerySelectorAll("tbody tr.sub td").Select(td => td.TextContent));
        Assert.Equal("E. Total of Lengths of Abnormal Points", cut.Find("table.rows tbody th").TextContent);
        Assert.Equal(["Column 1", "Column 2", "Column 3", "Total I", "Subtotal", "Subtract Column 4", "Total"], cut.FindAll("table.sums tbody th").Select(th => th.TextContent));
        Assert.Equal("G-7. Length of Seventh Point, if Present", cut.FindAll("table.rows tbody th")[8].TextContent);
    }

    [Fact]
    public void ANonTypicalSheetAddsTheAbnormalPointsAtTheEnd()
    {
        var cut = Sheet("score", 100000062);
        Assert.Single(cut.FindAll("table.abn"));  // no crown points
        Assert.Equal("Subtotals", cut.Find("table.abn tbody tr.sub td").TextContent);
        Assert.DoesNotContain("E. Total", cut.Find("table.rows tbody th").TextContent);  // no E row: the abnormal points are added after the subtraction
        Assert.Equal(["Column 1", "Column 2", "Column 3", "Subtotal", "Subtract Column 4", "Subtotal", "Add line E. Total", "Total"], cut.FindAll("table.sums tbody th").Select(th => th.TextContent));
    }

    // only the typical whitetail, mule, blacktail and Sitka deer have a diagram picture; the elk, the moose and the non-typical racks draw the guide picture, which exists
    [Theory]
    [InlineData("score", "Mule Deer (Typical)", "antler-diagram-Mule Deer")]
    [InlineData("score", "Sitka Deer (Typical)", "antler-diagram-Sitka Deer")]
    [InlineData("score", "Mule Deer (Non-Typical)", "antler-guide-Mule Deer (Non-Typical)")]
    [InlineData("score", "Roosevelt Elk", "antler-guide-Roosevelt Elk")]
    [InlineData("moose", "Moose (Typical)", "antler-guide-Moose")]
    [InlineData("horn", "Water Buffalo", "antler-guide-Bison")]
    public void TheInfoPictureIsADiagramOnlyWhereOneExists(string kind, string species, string slot) =>
        Assert.Equal(slot, SheetTab.Slot(new(kind, species, [], [], [], [], "", false, "", 0, "", "", "", "", 0, "", 0, 0, "", 1, DateTime.UnixEpoch, 1, 0, null)));

    // facts of a server that sends no keys: a whole number as it is (the points), as before
    [Fact]
    public void FactsWithoutKeysPrintWholeNumbersAsTheyAre()
    {
        var cut = Sheet(s => s with { Facts = [new("A. Points, right antler", 5), new("B. Tip-to-tip spread", 20.5)] });
        Assert.Equal(["5", "20.5000"], cut.FindAll("table.facts td").Take(2).Select(td => td.TextContent));
    }

    [Fact]
    public void AMooseSheetCountsItsAbnormalPointsAndHasNoSpreadCredit()
    {
        var cut = Sheet("score", 100000063);
        Assert.Equal(["Number of Points", "2", "1", "Total B", "3.0000"], cut.FindAll("table.abn tbody td").Select(td => td.TextContent));
        Assert.Equal(["A. Greatest Spread", "51.1811"], cut.FindAll("table.facts th, table.facts td").Select(c => c.TextContent));
        Assert.Equal(["B. Number of Abnormal Points on Both Antlers", "C. Number of Normal Points", "D. Width of Palm", "E. Length of Palm Including Brow Palm", "F. Circumference of Beam at Smallest Place", "Total"],
            cut.FindAll("table.rows tbody th").Select(th => th.TextContent));
        Assert.Equal(["Column 1", "Column 2", "Column 3", "Subtotal", "Subtract Column 4", "Total"], cut.FindAll("table.sums tbody th").Select(th => th.TextContent));
    }

    [Fact]
    public void ABisonSheetHasItsColumnsAndWhereEachCircumferenceWasTaken()
    {
        var cut = Sheet("score", 100000064);
        Assert.Empty(cut.FindAll("table.abn"));
        Assert.Equal(["", "Column 1", "Column 2", "Column 3", "", "Right Horn", "Left Horn", "Difference"], cut.FindAll("table.rows thead th").Select(th => th.TextContent));
        Assert.Equal(["A. Greatest Spread (not added to score)", "47.2441", "B. Tip to Tip Spread (not added to score)", "39.3701"], cut.FindAll("table.facts th, table.facts td").Select(c => c.TextContent));
        var places = cut.FindAll("table.rows .where").Select(w => w.TextContent);
        Assert.Equal(["Location: 9.0059", "Location: 18.0118", "Location: 27.0177"], places);
        Assert.Equal(["Column 1", "Column 2", "Subtotal", "Subtract Column 3", "FINAL SCORE"], cut.FindAll("table.sums tbody th").Select(th => th.TextContent));
        Assert.Equal("188.5826", cut.FindAll("table.sums tbody td")[^1].TextContent);
        Assert.Equal(["Colonne 1", "Colonne 2", "Sous-total", "SOUSTRAIRE Colonne 3", "POINTAGE FINAL"], InFrench(() => Sheet("score", 100000064)).FindAll("table.sums tbody th").Select(th => th.TextContent));
    }

    // a texture the build knows but no gender (an older server's sheet): the translated texture, with no letter
    [Fact]
    public void ATextureWithoutAGenderIsTheTranslatedTextureAlone()
    {
        var cut = InFrench(() => Sheet(s => s with { Gender = "" }));
        Assert.Equal("Commun", cut.FindAll("div.info dd")[1].TextContent);
        Assert.Equal("Common", Sheet(s => s with { Gender = "" }).FindAll("div.info dd")[1].TextContent);
    }

    // the sheets of the second group (ids 100000065 to 100000070 of the mock): a bear's skull, a coyote, a feral hog, a bighorn sheep, an ibex and a reindeer
    [Fact]
    public void ASkullSheetHasItsTwoMeasurementsAndTheirTotal()
    {
        var cut = Sheet("score", 100000065);
        Assert.Equal(["", "MEASUREMENTS"], cut.FindAll("table.rows thead th").Select(th => th.TextContent));
        Assert.Equal(["A. Greatest Length Without Lower Jaw", "13.4252", "B. Greatest Width", "8.0709"], cut.FindAll("table.rows tbody th, table.rows tbody td").Select(c => c.TextContent));
        Assert.Equal(["TOTALS", "21.4961"], cut.FindAll("table.sums th, table.sums td").Select(c => c.TextContent));
        Assert.Equal("MESURES", InFrench(() => Sheet("score", 100000065)).FindAll("table.rows thead th")[1].TextContent);
    }

    [Fact]
    public void AWeightSheetIsOneRowWithoutAHeader()
    {
        var cut = Sheet("score", 100000066);
        Assert.Empty(cut.FindAll("table.rows thead"));
        Assert.Equal(["Weight:", "31.0850"], cut.FindAll("table.rows th, table.rows td").Select(c => c.TextContent));
        Assert.Empty(cut.FindAll("table.sums"));
    }

    [Fact]
    public void ATusksSheetHasThreeColumnsAndMultipliesTheLengthBy50()
    {
        var cut = Sheet("score", 100000067);
        Assert.Equal(["", "Column 1", "Column 2", "Column 3", "", "Weight:", "T1. Length", "T2. Circ"], cut.FindAll("table.rows thead th").Select(th => th.TextContent));
        Assert.Equal(["Total weight", "Left tusk", "Right tusk", "TOTALS"], cut.FindAll("table.rows tbody th").Select(th => th.TextContent));
        Assert.Equal(["215.2000", "", "", "", "3.1496", "2.9921", "", "3.0709", "2.9134", "215.2000", "6.2205", "5.9055"], cut.FindAll("table.rows tbody td").Select(td => td.TextContent));
        Assert.Equal(["Column 1", "Column 2 x 50", "Column 3", "Total"], cut.FindAll("table.sums tbody th").Select(th => th.TextContent));
        Assert.Equal(["Colonne 1", "Colonne 2 x 50", "Colonne 3", "Total"], InFrench(() => Sheet("score", 100000067)).FindAll("table.sums tbody th").Select(th => th.TextContent));
    }

    [Fact]
    public void ASheepSheetSaysTheSpreadsAreNotCountedAndHasNoDifferenceForTheLength()
    {
        var cut = Sheet("score", 100000068);
        Assert.Equal("A & B DO NOT CALCULATE IN THE FINAL SCORE BUT ARE REQUIRED", cut.Find("p.note").TextContent);
        Assert.Equal(["A. Greatest Spread (Is Often Tip to Tip Spread)", "28.3465", "B. Tip to Tip Spread", "24.4094"], cut.FindAll("table.facts th, table.facts td").Select(c => c.TextContent));
        Assert.Equal(["", "Column 1", "Column 2", "Column 3", "", "Right Horn", "Left Horn", "Difference"], cut.FindAll("table.rows thead th").Select(th => th.TextContent));
        Assert.Equal(["38.5827", "37.7953", ""], Row(cut.Find("table.rows tbody tr")));  // the length has no difference
        Assert.Equal("Total", cut.FindAll("table.rows tbody th")[^1].TextContent);
        Assert.Equal(["Column 1", "Column 2", "Subtotal", "Subtract Column 3", "Total"], cut.FindAll("table.sums tbody th").Select(th => th.TextContent));
        Assert.Empty(cut.FindAll("table.rows .where"));
    }

    [Fact]
    public void AReindeerSheetCountsItsPointsAsWholeNumbersAndAddsTheSpreadCredit()
    {
        var cut = Sheet("score", 100000070);
        Assert.Equal(["", "Column 1", "Column 2", "Column 3", "", "Right Antler", "Left Antler", "Difference"], cut.FindAll("table.rows thead th").Select(th => th.TextContent));
        Assert.Equal(["A. Tip to Tip Spread (not added to score)", "33.4646", "B. Greatest Spread (not added to score)", "38.5827", "C. Inside Spread of Main Beams", "31.4961"], cut.FindAll("table.facts th, table.facts td").Select(c => c.TextContent));
        var rows = cut.FindAll("table.rows tbody tr");
        Assert.Equal(14, rows.Count);
        Assert.Equal(["14", "13", ""], Row(rows[0]));
        Assert.Equal(["2", "2", ""], Row(rows[1]));
        Assert.Equal(["43.3071", "42.5197", "0.7874"], Row(rows[2]));
        Assert.Equal(["Spread Credit", "Column 1", "Column 2", "Subtotal", "Subtract Column 3", "FINAL SCORE"], cut.FindAll("table.sums tbody th").Select(th => th.TextContent));
        Assert.Equal("Crédit pour l'envergure", InFrench(() => Sheet("score", 100000070)).FindAll("table.sums tbody th")[0].TextContent);
    }

    [Fact]
    public void ACicSheetSharesTheTotalAverageAndPointsOfAPairOfHorns()
    {
        var cut = Sheet("score", 100000069);
        Assert.Equal(["", "Measurement", "Total", "Average", "Factor", "Points"], cut.FindAll("table.cic thead th").Select(th => th.TextContent));
        var rows = cut.FindAll("table.cic tbody tr");
        Assert.Equal(10, rows.Count);
        Assert.Equal(["1. MEASUREMENTS", "2. Beauty points"], cut.FindAll("table.cic tr.heading th").Select(th => th.TextContent));
        Assert.Equal(["61.234 cm", "121.11 cm", "60.555 cm", "x 1", "60.555"], Row(rows[1]));
        Assert.Equal(["59.876 cm"], Row(rows[2]));  // the right horn: its total, average, factor and points are the left row's
        Assert.Equal(["10.9 cm", "", "", "x 1", "10.9"], Row(rows[3]));
        Assert.Equal(["", "0-3 Points", "", "", "2"], Row(rows[7]));
        Assert.Equal(["Total", "141.9550"], [cut.Find("table.sums th").TextContent, cut.Find("table.sums td").TextContent]);
        Assert.Equal("Couleur", InFrench(() => Sheet("score", 100000069)).FindAll("table.cic tbody th")[7].TextContent.Replace("2.1 ", ""));
    }
}
