using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

public sealed class VideoModalTests : UiPageContext
{
    static readonly string[] Titles = ["First: 10", "Second: 20", "Third: 30"];

    IRenderedComponent<VideoModal> Gallery(int index = 0, IReadOnlyList<string>? urls = null) => Render<VideoModal>(p => p
        .Add(v => v.Title, "").Add(v => v.Titles, Titles).Add(v => v.Slots, ["photo-1", "photo-2", "photo-3"]).Add(v => v.Index, index).Add(v => v.Urls, urls ?? []));

    [Fact]
    public void ASingleVideoShowsItsSlotAndTitleWithNoArrows()
    {
        var cut = Render<VideoModal>(p => p.Add(v => v.Title, "A film").Add(v => v.Slot, "video-3"));
        Assert.Equal("A film", cut.Find("p").TextContent);
        Assert.Equal("video-3", cut.Find(".frame .asset-slot").GetAttribute("aria-label"));
        Assert.Empty(cut.FindAll("button.nav"));
    }

    [Fact]
    public void TheArrowsGoThroughThePicturesInACircle()
    {
        var cut = Gallery();
        Assert.Equal("First: 10", cut.Find("p").TextContent);
        Assert.Equal("photo-1", cut.Find(".frame .asset-slot").GetAttribute("aria-label"));

        cut.Find("button.prev").Click();
        Assert.Equal("Third: 30", cut.Find("p").TextContent);
        cut.Find("button.next").Click();
        Assert.Equal("First: 10", cut.Find("p").TextContent);
        cut.Find("button.next").Click();
        Assert.Equal("photo-2", cut.Find(".frame .asset-slot").GetAttribute("aria-label"));
    }

    [Fact]
    public void TheArrowKeysMoveAndEscapeClosesTheDialog()
    {
        Modal.Show<VideoModal>();
        var cut = Gallery(1);

        cut.Find(".video").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal("Third: 30", cut.Find("p").TextContent);
        cut.Find(".video").KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" });
        cut.Find(".video").KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" });
        Assert.Equal("First: 10", cut.Find("p").TextContent);
        cut.Find(".video").KeyDown(new KeyboardEventArgs { Key = "a" });
        Assert.Equal("First: 10", cut.Find("p").TextContent);
        Assert.NotNull(Modal.Type);

        cut.Find(".video").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Null(Modal.Type);
    }

    [Fact]
    public void ASingleVideoIgnoresTheArrowKeys()
    {
        var cut = Render<VideoModal>(p => p.Add(v => v.Title, "A film"));
        cut.Find(".video").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal("A film", cut.Find("p").TextContent);
    }

    [Fact]
    public void PicturesWithAddressesAreDrawnFromThemAndTheCloseButtonCloses()
    {
        Modal.Show<VideoModal>();
        var cut = Gallery(1, ["https://example.test/a.jpg", "https://example.test/b.jpg", "https://example.test/c.jpg"]);
        Assert.Equal("https://example.test/b.jpg", cut.Find(".frame img").GetAttribute("src"));
        Assert.Empty(cut.FindAll(".frame .asset-slot:not(img)"));

        cut.Find("button.close").Click();
        Assert.Null(Modal.Type);
    }
}
