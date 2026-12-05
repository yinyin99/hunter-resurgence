using System.Text.Json.Nodes;
using Resurgence.Server;

namespace Resurgence.Server.Tests;

/// <summary>The worked score sheet of the species scored by weight: the pound families show the weight, the others only the picture, and the picture is the species' own, by gender where the original has one for each.</summary>
public class SheetWeightFamilyTests
{
    [Fact]
    public void APoundSpeciesShowsItsWeightInPoundsAndItsOwnPicture()
    {
        var sheet = Scoring.SheetHtml(4, "TEST_BEAR", "Test Bear", new JsonObject(), JsonValue.Create(90000), JsonValue.Create(0))!;
        Assert.Contains("<td class=\"scoresheet-label\" rowspan=\"2\">Weight</td>", sheet);
        Assert.Contains("<td class=\"basevalue\">198.4160</td>", sheet);  // 90 kg
        Assert.Contains("test_bear", sheet);
    }

    [Theory]
    [InlineData(27, "northern_pintail")]  // a picture that is not its define
    [InlineData(21, "test_goose")]
    [InlineData(53, "test_goose")]
    public void ASpeciesScoredByAnotherUnitShowsNoWeightTable(int species, string picture)
    {
        var sheet = Scoring.SheetHtml(species, "TEST_GOOSE", "Test Goose", new JsonObject(), JsonValue.Create(4500), JsonValue.Create(0))!;
        Assert.DoesNotContain("Weight", sheet);
        Assert.Contains(picture, sheet);
    }

    [Theory]
    [InlineData(0, "test_sow_male")]
    [InlineData(1, "test_sow_female")]
    public void ASpeciesWithAPictureForEachGenderShowsThatOfTheAnimal(int gender, string picture)
    {
        var sheet = Scoring.SheetHtml(58, "TEST_SOW", "Test Sow", new JsonObject(), JsonValue.Create(70000), JsonValue.Create(gender))!;
        Assert.Contains(picture, sheet);
    }

    [Fact]
    public void ASpeciesOfNoSheetFamilyHasNoSheet() => Assert.Null(Scoring.SheetHtml(9, "TEST_SKULL", "Test Skull", new JsonObject(), JsonValue.Create(1000), JsonValue.Create(0)));
}
