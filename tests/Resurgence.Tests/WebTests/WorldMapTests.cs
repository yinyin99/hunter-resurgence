using System.Text.Json.Nodes;
using Resurgence.Ui;

namespace Resurgence.Tests.WebTests;

public sealed class WorldMapTests
{
    // the table is the facts file's reserve boxes: a changed box moves every marker of the reserve, so the two must not drift
    [Fact]
    public void TheTableHoldsTheBoxOfEveryReserveOfTheFactsFile()
    {
        var reserves = JsonNode.Parse(File.ReadAllText(Repo.Path("server", "facts", "facts.json")))!["reserves"]!.AsArray();

        Assert.Equal(12, reserves.Count);
        foreach (var r in reserves)
        {
            var b = r!["map"]!.AsArray().Select(v => (int)v!).ToArray();
            Assert.Equal((b[0], b[1], b[2], b[3]), WorldMap.Boxes[(int)r["id"]!]);
        }
    }

    // the world picture is the square from -16384 to 16384 in world x and z; reserve 1's box is (-16384, 2048) to (-8848, 9584): at the left edge and 56.25 % down, 7536 of 32768 units wide
    [Fact]
    public void AStartIsPlacedByItsReservesBoxOnTheWorldPicture()
    {
        var (x0, y0) = WorldMap.At(1, 0, 0)!.Value;
        var (x1, y1) = WorldMap.At(1, 100, 100)!.Value;
        var box = WorldMap.Box(1)!.Value;
        Assert.Equal((0, 56.25), (x0, y0));
        Assert.Equal((22.998, 79.248), (Math.Round(x1, 3), Math.Round(y1, 3)));
        Assert.Equal((0, 56.25, 22.998, 22.998), (box.X, box.Y, Math.Round(box.Width, 3), Math.Round(box.Height, 3)));
        Assert.Null(WorldMap.At(99, 50, 50));
        Assert.Null(WorldMap.Box(99));
    }
}
