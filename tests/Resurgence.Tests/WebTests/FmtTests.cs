using System.Globalization;
using Resurgence.Services;
using Resurgence.Ui;

namespace Resurgence.Tests.WebTests;

/// <summary>Statistics use a point in every language; sizes and times use the unit texts of the UI language.</summary>
public class FmtTests
{
    // the culture is set for this thread only and put back
    static void In(string culture, string ui, Action a)
    {
        var (c, u) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (CultureInfo.GetCultureInfo(culture), CultureInfo.GetCultureInfo(ui));
        try { a(); }
        finally { (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (c, u); }
    }

    // the time zone of the pages' times: the account's choice, else the browser's, else UTC; a name this machine does not know is skipped
    [Fact]
    public void TheZoneIsTheAccountsThenTheBrowsersThenUtcAndATimeIsOnThatClock()
    {
        var harvest = new DateTime(2026, 10, 2, 13, 42, 0);  // UTC
        Assert.Equal("2026-10-02 15:42", Fmt.Zoned(harvest, Fmt.Zone("Europe/Paris", "Asia/Tokyo")));
        Assert.Equal("2026-10-02 22:42", Fmt.Zoned(harvest, Fmt.Zone(null, "Asia/Tokyo")));
        Assert.Equal("2026-10-02 22:42", Fmt.Zoned(harvest, Fmt.Zone("Not/AZone", "Asia/Tokyo")));
        Assert.Equal("2026-10-02 13:42", Fmt.Zoned(harvest, Fmt.Zone("", null)));
        Assert.Equal("2026-10-02 13:42", Fmt.Zoned(harvest, null));
        Assert.Equal("2026-01-02 14:42", Fmt.Zoned(new DateTime(2026, 1, 2, 13, 42, 0), Fmt.Zone("Europe/Paris", null)));  // winter time
    }

    // a time that could be misread names its zone by the offset it has at that time
    [Fact]
    public void ATimeNamesItsZoneByItsOffsetThen()
    {
        var paris = Fmt.Zone("Europe/Paris", null);
        Assert.Equal("Oct 21st 09:00 UTC+2", Fmt.Clock(new DateTime(2026, 10, 21, 7, 0, 0), paris));
        Assert.Equal("Dec 21st 08:00 UTC+1", Fmt.Clock(new DateTime(2026, 12, 21, 7, 0, 0), paris));
        Assert.Equal("Oct 21st 07:00 UTC", Fmt.Clock(new DateTime(2026, 10, 21, 7, 0, 0), null));
        Assert.Equal("Oct 21st 2026, 12:30 UTC+5:30", Fmt.ClockLong(new DateTime(2026, 10, 21, 7, 0, 0), Fmt.Zone("Asia/Kolkata", null)));
        Assert.Equal("Oct 20th 2026, 21:00 UTC-10", Fmt.ClockLong(new DateTime(2026, 10, 21, 7, 0, 0), Fmt.Zone("Pacific/Honolulu", null)));  // the date moves with the zone
        Assert.Equal("2026-10-02 15:42:09 UTC+2", Fmt.Stamp(new DateTime(2026, 10, 2, 13, 42, 9), paris));
        Assert.Equal("2026-10-02 15:42 UTC+2", Fmt.Named(new DateTime(2026, 10, 2, 13, 42, 0), paris));
    }

    // a bonus event's days are the days of the viewer's zone: Saturday 23:00 UTC is already Sunday in Paris
    [Fact]
    public void AnEventLineShowsTheDaysOfTheZone()
    {
        var e = new HuntingEvent("Made-up", new(2026, 11, 21, 23, 0, 0, TimeSpan.Zero), new(2026, 11, 23, 23, 0, 0, TimeSpan.Zero), 2);
        Assert.Equal("×2, 21–23 Nov", Fmt.EventLine(e, null));
        Assert.Equal("×2, 22–23 Nov", Fmt.EventLine(e, Fmt.Zone("Europe/Paris", null)));
    }

    [Fact]
    public void NumbersKeepTheirPointInAComaCulture() => In("fr-FR", "en", () =>
    {
        Assert.Equal("79.31%", Fmt.Pct(79.314));
        Assert.Equal("12.3456", Fmt.Score(12.3456));
        Assert.Equal(["0", "6", "97.532"], new[] { Fmt.Raw(0), Fmt.Raw(6), Fmt.Raw(97.532) });  // as the server sent them
        Assert.Equal("124.53m (408.56ft)", Fmt.Metres(124.53));
        Assert.Equal("508.8m (1669.3ft)", Fmt.Board("range", 508.8));
        Assert.Equal("13", Fmt.Board("hunterscore", 12.7));
        Assert.Equal("12.7000", Fmt.Board("other", 12.7));
    });

    [Theory]
    [InlineData(1, "Jul 1st")]
    [InlineData(2, "Jul 2nd")]
    [InlineData(3, "Jul 3rd")]
    [InlineData(4, "Jul 4th")]
    [InlineData(11, "Jul 11th")]
    [InlineData(12, "Jul 12th")]
    [InlineData(13, "Jul 13th")]
    [InlineData(21, "Jul 21st")]
    [InlineData(22, "Jul 22nd")]
    [InlineData(23, "Jul 23rd")]
    public void MonthDayIsEnglishWithItsSuffix(int day, string expected) => In("fr-FR", "fr", () => Assert.Equal(expected, Fmt.MonthDay(new DateTime(2026, 7, day))));

    [Fact]
    public void DaysLeftIsLessThanOneUpToADay()
    {
        Assert.Equal("< 1", Fmt.DaysLeft(0.5));
        Assert.Equal("2", Fmt.DaysLeft(2.4));
        Assert.Equal("0", Fmt.DaysLeft(0));
    }

    [Fact]
    public void SizesAndTimesUseTheUnitTextsOfTheLanguage() => In("en", "en", () =>
    {
        var l = TestLoc.Make();
        Assert.Equal("1 KB", l.Size(1536));
        Assert.Equal("9m 05s", l.Elapsed(9 * 60 + 5));
        Assert.Equal("1d 1h 1m 01s", l.Duration(90061));
        Assert.Equal("37d 15h", l.Playtime(903 * 3600));
        Assert.Equal("3h", l.Playtime(3 * 3600));
        Assert.Equal("1234d", l.Playtime(1234 * 86400));
        Assert.Equal("12m 5s", l.Playtime(12 * 60 + 5));
        Assert.Equal("a few seconds ago", l.Ago(TimeSpan.FromSeconds(30)));
        Assert.Equal("2 minutes ago", l.Ago(TimeSpan.FromSeconds(100)));
    });
}
