using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Ui;
using Resurgence.Ui.Components;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

/// <summary>The score sheet's map and trophy shot, on the mock's two sheets: the typical one has three hits on reserve 2 and a trophy shot, the antler one has neither.</summary>
public sealed class SheetTabTests : UiContext
{
    IRenderedComponent<SheetTab> Sheet(string kind, long id) =>
        Render<SheetTab>(p => p.Add(s => s.Handle, "Hunter01").Add(s => s.Kind, kind).Add(s => s.Id, id));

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
