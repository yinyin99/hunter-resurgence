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
        Assert.Equal("2026-10-02 15:42", Fmt.Zoned(harvest, Fmt.Zone("Europe/Paris", "Asia/Tokyo"), null, null));
        Assert.Equal("2026-10-02 22:42", Fmt.Zoned(harvest, Fmt.Zone(null, "Asia/Tokyo"), null, null));
        Assert.Equal("2026-10-02 22:42", Fmt.Zoned(harvest, Fmt.Zone("Not/AZone", "Asia/Tokyo"), null, null));
        Assert.Equal("2026-10-02 13:42", Fmt.Zoned(harvest, Fmt.Zone("", null), null, null));
        Assert.Equal("2026-10-02 13:42", Fmt.Zoned(harvest, null, null, null));
        Assert.Equal("2026-01-02 14:42", Fmt.Zoned(new DateTime(2026, 1, 2, 13, 42, 0), Fmt.Zone("Europe/Paris", null), null, null));  // winter time
    }

    // a time that could be misread names its zone by the offset it has at that time
    [Fact]
    public void ATimeNamesItsZoneByItsOffsetThen()
    {
        var paris = Fmt.Zone("Europe/Paris", null);
        Assert.Equal("10-21 09:00 UTC+2", Fmt.Clock(new DateTime(2026, 10, 21, 7, 0, 0), paris, null, null));
        Assert.Equal("12-21 08:00 UTC+1", Fmt.Clock(new DateTime(2026, 12, 21, 7, 0, 0), paris, null, null));
        Assert.Equal("10-21 07:00 UTC", Fmt.Clock(new DateTime(2026, 10, 21, 7, 0, 0), null, null, null));
        Assert.Equal("2026-10-21, 12:30 UTC+5:30", Fmt.ClockLong(new DateTime(2026, 10, 21, 7, 0, 0), Fmt.Zone("Asia/Kolkata", null), null, null));
        Assert.Equal("2026-10-20, 21:00 UTC-10", Fmt.ClockLong(new DateTime(2026, 10, 21, 7, 0, 0), Fmt.Zone("Pacific/Honolulu", null), null, null));  // the date moves with the zone
        Assert.Equal("2026-10-02 15:42:09 UTC+2", Fmt.Stamp(new DateTime(2026, 10, 2, 13, 42, 9), paris, null, null));
        Assert.Equal("2026-10-02 15:42 UTC+2", Fmt.Named(new DateTime(2026, 10, 2, 13, 42, 0), paris, null, null));
    }

    // a bonus event's days are the days of the viewer's zone: Saturday 23:00 UTC is already Sunday in Paris
    [Fact]
    public void AnEventLineShowsTheDaysOfTheZone()
    {
        var e = new HuntingEvent("Made-up", new(2026, 11, 21, 23, 0, 0, TimeSpan.Zero), new(2026, 11, 23, 23, 0, 0, TimeSpan.Zero), 2);
        Assert.Equal("×2, 11-21 – 11-23", Fmt.EventLine(e, null, null));
        Assert.Equal("×2, 22/11 – 23/11", Fmt.EventLine(e, Fmt.Zone("Europe/Paris", null), "dd/MM/yyyy"));
        Assert.Equal("×2, 11/22 – 11/23", Fmt.EventLine(e, Fmt.Zone("Europe/Paris", null), "MM/dd/yyyy"));
    }

    // #1497: a date whose day is 12 or less, so a swapped day and month shows; the pages' text is the same in every language
    [Theory]
    [InlineData("yyyy-MM-dd", "2026-03-04", "03-04", "2026-03-04, ")]
    [InlineData("dd/MM/yyyy", "04/03/2026", "04/03", "04/03/2026, ")]
    [InlineData("MM/dd/yyyy", "03/04/2026", "03/04", "03/04/2026, ")]
    public void ADateIsWrittenInTheFormatTheAccountChose(string format, string date, string withoutYear, string longPrefix) => In("fr-FR", "fr", () =>
    {
        var paris = Fmt.Zone("Europe/Paris", null);
        var utc = new DateTime(2026, 3, 4, 14, 42, 0);  // 15:42 in Paris
        Assert.Equal(date, Fmt.Date(new DateTime(2026, 3, 4), format));
        Assert.Equal(date, Fmt.Date(new DateOnly(2026, 3, 4), format));
        Assert.Equal(withoutYear, Fmt.ShortDate(utc, format));
        Assert.Equal(date + " 15:42", Fmt.Zoned(utc, paris, format, null));
        Assert.Equal(withoutYear + " 15:42 UTC+1", Fmt.Clock(utc, paris, format, null));
        Assert.Equal(longPrefix + "15:42 UTC+1", Fmt.ClockLong(utc, paris, format, null));
        Assert.Equal(date + " 15:42:00 UTC+1", Fmt.Stamp(utc, paris, format, null));
        Assert.Equal(date + " 15:42 UTC+1", Fmt.Named(utc, paris, format, null));
    });

    // #1497: the time format, in the other languages too; 00:05 is 12:05 AM and 12:30 is 12:30 PM, so the hour 12 is not misread; the date format goes along
    [Theory]
    [InlineData("HH:mm", 14, 30, "14:30", "14:30:07")]
    [InlineData("h:mm tt", 14, 30, "2:30 PM", "2:30:07 PM")]
    [InlineData("HH:mm", 0, 5, "00:05", "00:05:07")]
    [InlineData("h:mm tt", 0, 5, "12:05 AM", "12:05:07 AM")]
    [InlineData("h:mm tt", 12, 30, "12:30 PM", "12:30:07 PM")]
    public void ATimeIsWrittenInTheFormatTheAccountChose(string format, int hour, int minute, string time, string withSeconds) => In("fr-FR", "fr", () =>
    {
        var utc = new DateTime(2026, 3, 4, hour, minute, 7);
        Assert.Equal(time, Fmt.Time(utc, format));
        Assert.Equal(withSeconds, Fmt.Time(utc, format, seconds: true));
        Assert.Equal("04/03/2026 " + time, Fmt.Zoned(utc, null, "dd/MM/yyyy", format));
        Assert.Equal("03/04/2026, " + time + " UTC", Fmt.ClockLong(utc, null, "MM/dd/yyyy", format));
        Assert.Equal("2026-03-04 " + withSeconds + " UTC", Fmt.Stamp(utc, null, null, format));
        Assert.Equal("04/03 " + time + " UTC", Fmt.Clock(utc, null, "dd/MM/yyyy", format));
        Assert.Equal("2026-03-04 " + time + " UTC", Fmt.Named(utc, null, null, format));
    });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("H:m")]
    public void NoTimeFormatOrAnUnknownOneIs24Hours(string? format) => Assert.Equal("14:30", Fmt.Time(new DateTime(2026, 3, 4, 14, 30, 0), format));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("d/M/yy")]
    public void NoFormatOrAnUnknownOneIsTheDefault(string? format) => Assert.Equal("2026-03-04", Fmt.Date(new DateTime(2026, 3, 4), format));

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
