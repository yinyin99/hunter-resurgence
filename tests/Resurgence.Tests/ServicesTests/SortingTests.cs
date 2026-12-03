using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Resurgence.Services;
using Resurgence.Ui;

namespace Resurgence.Tests.ServicesTests;

public class SortingTests
{
    static void In(string culture, Action test)
    {
        var before = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        try { test(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = before; }
    }

    [Fact]
    public void CaseDoesNotMatterAndAnEqualNameKeepsItsPlace() => In("en", () =>
    {
        var rows = new[] { (Name: "bow", Id: 1), (Name: "Axe", Id: 2), (Name: "AXE", Id: 3), (Name: "Bow", Id: 4) };
        Assert.Equal([2, 3, 1, 4], rows.Alphabetical(r => r.Name).Select(r => r.Id));
    });

    [Fact]
    public void ThenAlphabeticalOrdersTheEqualNamesByTheSecondKey() => In("en", () =>
    {
        var rows = new[] { ("Rifle", "Soft"), ("Bow", "Hard"), ("Rifle", "hollow") };
        Assert.Equal([("Bow", "Hard"), ("Rifle", "hollow"), ("Rifle", "Soft")], rows.Alphabetical(r => r.Item1).ThenAlphabetical(r => r.Item2));
    });

    [Fact]
    public void AnAccentedNameSitsWithItsLetterInFrenchNotAfterZ() => In("fr", () =>
        Assert.Equal(["e", "élan", "f", "zèbre"], new[] { "zèbre", "f", "élan", "e" }.Alphabetical(n => n)));

    [Fact]
    public void TranslatedAndUntranslatedNamesAreSortedByWhatTheyShow() => In("fr", () =>
    {
        var l = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider().GetRequiredService<IStringLocalizer<Strings>>();
        // Moose is "Élan" and Axis Deer "Cerf axis"; "Test Creature" has no term and stays English
        string[] species = ["Test Creature", "Moose", "Bison", "Axis Deer", "Banteng"];
        Assert.Equal(["Banteng", "Bison", "Cerf axis", "Élan", "Test Creature"], species.Alphabetical(s => l.Term(s)).Select(s => l.Term(s)));
        Assert.Equal(["Axis Deer", "Banteng", "Bison", "Moose", "Test Creature"], species.Alphabetical(s => s));  // by the English names it is another order
    });
}
