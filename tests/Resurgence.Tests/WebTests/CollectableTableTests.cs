using Bunit;
using Resurgence.Services;
using Resurgence.Ui.Components;

namespace Resurgence.Tests.WebTests;

public sealed class CollectableTableTests : UiContext
{
    [Fact]
    public void TheTableShowsTheDecimalTotalAndMaxAsHuntScoresAreShownAndSortsByName()
    {
        var cut = Render<CollectableTable>(p => p.Add(x => x.Rows, [new CollectableStat("Rare Fungus", 3, 12.345, 4.5), new CollectableStat("Antler", 1, 88.9, 88.9)]));
        var rows = cut.FindAll("tbody tr").Select(r => r.QuerySelectorAll("td").Skip(1).Select(c => c.TextContent).ToArray()).ToArray();
        Assert.Equal([["Antler", "1", "88.9000", "88.9000"], ["Rare Fungus", "3", "12.3450", "4.5000"]], rows);
    }
}
