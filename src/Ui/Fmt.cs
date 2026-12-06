using System.Globalization;
using Microsoft.Extensions.Localization;
using Resurgence.Services;

namespace Resurgence.Ui;

/// <summary>Date formats of the old interface: English month names in every language (the old French screens show them too).</summary>
public static class Fmt
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    /// <summary>Jul 9th</summary>
    public static string MonthDay(DateTime d) => $"{d.ToString("MMM", English)} {d.Day}{(d.Day % 100 is >= 11 and <= 13 ? "th" : (d.Day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" })}";

    /// <summary>21m 39s, with days and hours in front when needed. The old code zero-pads only the values 1 to 8 (kept).</summary>
    public static string Elapsed(this IStringLocalizer l, int seconds)
    {
        static string Pad(int n) => n is >= 1 and <= 8 ? "0" + n : n.ToString();
        var (d, h, m, s) = (seconds / 86400, seconds / 3600 % 24, seconds / 60 % 60, seconds % 60);
        return Units(l, d, h, Pad(m), Pad(s));
    }

    // 1d 16h 5m 32s with the unit texts of the language; days and hours only when needed
    static string Units(IStringLocalizer l, int d, int h, string m, string s) =>
        (d > 0 ? l["Fmt.Days", d] + " " : "") + (d > 0 || h > 0 ? l["Fmt.Hours", h] + " " : "") + l["Fmt.Minutes", m] + " " + l["Fmt.Seconds", s];

    /// <summary>117.74 MB: binary units, two decimals for GB and MB, none below.</summary>
    public static string Size(this IStringLocalizer l, long bytes) => bytes switch
    {
        >= 1L << 30 => l["Fmt.Gb", ((double)bytes / (1L << 30)).ToString("0.00")],
        >= 1 << 20 => l["Fmt.Mb", ((double)bytes / (1 << 20)).ToString("0.00")],
        >= 1 << 10 => l["Fmt.Kb", bytes >> 10],
        _ => l["Fmt.Bytes", bytes],
    };

    /// <summary>A UTC time on the clock of <paramref name="zone"/> (null: UTC).</summary>
    public static DateTime Local(DateTime utc, TimeZoneInfo? zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone ?? TimeZoneInfo.Utc);

    /// <summary>The zone as a time shows it, by its offset at that time: UTC, UTC+2, UTC-3:30 (the zone's names are not the same on every machine).</summary>
    public static string ZoneName(DateTime utc, TimeZoneInfo? zone)
    {
        var o = (zone ?? TimeZoneInfo.Utc).GetUtcOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        var a = o.Duration();
        return o == TimeSpan.Zero ? "UTC" : $"UTC{(o < TimeSpan.Zero ? '-' : '+')}{(int)a.TotalHours}{(a.Minutes > 0 ? ":" + a.Minutes.ToString("00") : "")}";
    }

    /// <summary>Oct 21st 07:00 UTC+2</summary>
    public static string Clock(DateTime utc, TimeZoneInfo? zone) => $"{MonthDay(Local(utc, zone))} {Local(utc, zone):HH:mm} {ZoneName(utc, zone)}";

    /// <summary>2026-10-02 15:42 UTC+2: one time on its own, with its zone.</summary>
    public static string Named(DateTime utc, TimeZoneInfo? zone) => $"{Zoned(utc, zone)} {ZoneName(utc, zone)}";

    /// <summary>The corner ribbon of something on sale: SALE, with the discount when it has a sale: SALE -25%.</summary>
    public static string SaleTag(this IStringLocalizer l, StoreSale? s) => s is not null ? $"{l["Store.SaleTag"]} -{s.Percent}%" : l["Store.SaleTag"];

    /// <summary>Sale ends Nov 30th 07:00 UTC+1</summary>
    public static string SaleEnds(this IStringLocalizer l, StoreSale s, TimeZoneInfo? zone) => l["Store.SaleEnds", Clock(s.Until.UtcDateTime, zone)];

    /// <summary>Oct 21st 2026, 07:00 UTC+2</summary>
    public static string ClockLong(DateTime utc, TimeZoneInfo? zone) => $"{MonthDay(Local(utc, zone))} {Local(utc, zone):yyyy}, {Local(utc, zone):HH:mm} {ZoneName(utc, zone)}";

    /// <summary>A leaderboard value: scores with 4 decimals, ranges as 508.8m (1669.3ft), the other boards whole numbers; <paramref name="imperial"/> puts the yards first: 556.4yd (508.8m).</summary>
    public static string Board(string kind, double v, bool imperial = false) => kind switch
    {
        "range" => Distance(v, "0.0", imperial),
        "hunterscore" or "lanebandit" or "bustthrough" => v.ToString("0", English),
        _ => v.ToString("0.0000", English),
    };

    /// <summary>A bonus event (one with a multiplier) of the hunting statistics: "×2, 21–23 Nov", "×3, 22 Nov", "×1.5, 29 Nov–1 Dec". English month names in every language, like the other date helpers here; the end is exclusive,
    /// so a Monday midnight shows the Sunday; the days are those of <paramref name="zone"/>.</summary>
    public static string EventLine(HuntingEvent e, TimeZoneInfo? zone)
    {
        var (s, t) = (Local(e.Start.UtcDateTime, zone), Local(e.End.UtcDateTime.AddSeconds(-1), zone));
        if (t < s) t = s;
        var days = s.Date == t.Date ? s.ToString("d MMM", English) : s.Month == t.Month && s.Year == t.Year ? s.Day + "–" + t.ToString("d MMM", English) : s.ToString("d MMM", English) + "–" + t.ToString("d MMM", English);
        return "×" + Num(e.Multiplier ?? 1, "0.##") + ", " + days;
    }

    /// <summary>The zone the pages show times in: the one the account chose, else the browser's, else UTC (also for a name this machine does not know).</summary>
    public static TimeZoneInfo Zone(string? chosen, string? browser) =>
        new[] { chosen, browser }.Select(name => !string.IsNullOrEmpty(name) && TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone) ? zone : null).FirstOrDefault(zone => zone is not null) ?? TimeZoneInfo.Utc;

    /// <summary>2026-10-02 15:42: a UTC time on the clock of <paramref name="zone"/> (null: UTC); no zone named, for the times of a table or a sheet.</summary>
    public static string Zoned(DateTime utc, TimeZoneInfo? zone) => Local(utc, zone).ToString("yyyy-MM-dd HH:mm", English);

    /// <summary>2026-08-19 15:26:35 UTC+2: a UTC time on the clock of <paramref name="zone"/> (null: UTC), with its zone.</summary>
    public static string Stamp(DateTime utc, TimeZoneInfo? zone) => Local(utc, zone).ToString("yyyy-MM-dd HH:mm:ss", English) + " " + ZoneName(utc, zone);

    /// <summary>The name is a zone this machine knows.</summary>
    public static bool Known(string? name) => !string.IsNullOrEmpty(name) && TimeZoneInfo.TryFindSystemTimeZoneById(name, out _);

    /// <summary>The days an item is owned for: "< 1" up to a day, else rounded.</summary>
    public static string DaysLeft(double d) => d is > 0 and < 1 ? "< 1" : Math.Round(d).ToString();

    /// <summary>The "fromNow" wording of the old pages: a minute ago, an hour ago, 3 days ago.</summary>
    public static string Ago(this IStringLocalizer l, TimeSpan a) => a.TotalSeconds switch
    {
        < 45 => l["Fmt.AgoSeconds"],
        < 90 => l["Fmt.AgoMinute"],
        < 45 * 60 => l["Fmt.AgoMinutes", Math.Round(a.TotalMinutes)],
        < 90 * 60 => l["Fmt.AgoHour"],
        < 22 * 3600 => l["Fmt.AgoHours", Math.Round(a.TotalHours)],
        < 36 * 3600 => l["Fmt.AgoDay"],
        _ => l["Fmt.AgoDays", Math.Round(a.TotalDays)],
    };

    /// <summary>1d 16h 5m 32s: minutes are not padded, seconds have two digits.</summary>
    public static string Duration(this IStringLocalizer l, int seconds) =>
        Units(l, seconds / 86400, seconds / 3600 % 24, (seconds / 60 % 60).ToString(), (seconds % 60).ToString("00"));

    /// <summary>A hunt's start as the original lists it: the lodge's name, "Tent" for a hunt that started without one or at a tent (the server sends ""), "Unknown" for a place the server's catalogue does not list (<paramref name="unknown"/>).</summary>
    public static string Lodge(this IStringLocalizer l, string lodge, bool unknown = false) => unknown ? l["Stat.LodgeUnknown"] : lodge == "" ? l["Stat.LodgeTent"] : lodge;

    /// <summary>The name of an animal's coat in the player's language (Albino, Melanistic); the name itself when the language has none.</summary>
    public static string Texture(this IStringLocalizer l, string name) => l["Tex." + name] is { ResourceNotFound: false } s ? s.Value : name;

    /// <summary>124.53m (408.56ft); imperial, as the game shows it when the player chose it: 136.19yd (124.53m).</summary>
    public static string Metres(double m, bool imperial = false) => Distance(m, "0.00", imperial);

    /// <summary>The score sheet's shot distance: 123.456 m (405.0 ft); imperial: 135.012 yd (123.456 m).</summary>
    public static string ShotDistance(double m, bool imperial = false) =>
        imperial ? $"{Num(m * Yards, "0.000")} yd ({Num(m, "0.000")} m)" : $"{Num(m, "0.000")} m ({Num(m * 3.28084, "0.0")} ft)";

    /// <summary>The game's own factors for the imperial units (<c>account.use_imperial</c>): metres to yards, kilograms to pounds.</summary>
    public const double Yards = 1.09361, Pounds = 2.20462;

    static string Distance(double m, string format, bool imperial) =>
        imperial ? $"{(m * Yards).ToString(format, English)}yd ({m.ToString(format, English)}m)" : $"{m.ToString(format, English)}m ({(m * 3.28084).ToString(format, English)}ft)";

    /// <summary>4.123 kg (9.1 lbs); imperial: 9.1 lbs (4.123 kg).</summary>
    public static string Weight(double kg, bool imperial = false) =>
        imperial ? $"{(kg * Pounds).ToString("0.0", English)} lbs ({kg.ToString("0.000", English)} kg)" : $"{kg.ToString("0.000", English)} kg ({(kg * Pounds).ToString("0.0", English)} lbs)";

    /// <summary>102.89 km (63.93 miles)</summary>
    public static string Kilometres(this IStringLocalizer l, double km) => l["Fmt.Kilometres", km.ToString("0.00", English), (km * 0.621371192).ToString("0.00", English)];

    /// <summary>37d 15h, 3h 12m, 12m 5s: the two largest units (a zero second unit is left out), each unit text glued with a no-break space so a number never parts from its unit.</summary>
    public static string Playtime(this IStringLocalizer l, int seconds)
    {
        string Unit(string key, int n) => l[key, n.ToString(English)].Value.Replace(' ', '\u00A0');
        string Part(string key, int n) => n > 0 ? Unit(key, n) : "";
        var (big, small) = seconds switch
        {
            >= 86400 => (Unit("Fmt.Days", seconds / 86400), Part("Fmt.Hours", seconds / 3600 % 24)),
            >= 3600 => (Unit("Fmt.Hours", seconds / 3600), Part("Fmt.Minutes", seconds / 60 % 60)),
            >= 60 => (Unit("Fmt.Minutes", seconds / 60), Part("Fmt.Seconds", seconds % 60)),
            _ => (Unit("Fmt.Seconds", seconds), ""),
        };
        return (big + " " + small).TrimEnd();
    }

    /// <summary>79.31%: always with a point, in every language.</summary>
    public static string Pct(double v) => v.ToString("0.00", English) + "%";

    /// <summary>A collectable type's total as the original writes it by category: 12g / 0.42oz (mushroom), 5 points (egg, pumpkin), 40mm / 1.57in (feather), 5 points (Uncommon) (skull, present), -- (artifact, fossils); the other
    /// categories a whole number. English in every language, as the original's.</summary>
    public static string CollectableTotal(string category, double v) => category switch
    {
        "mushroom" => $"{Math.Round(v)}g / {(v * 0.0352739619).ToString("0.00", English)}oz",
        "easter_egg" or "pumpkin" => Points(v),
        "feather" => $"{Math.Round(v)}mm / {(v * 0.0393701).ToString("0.00", English)}in",
        "artifact" or "recent_fossil" or "old_fossil" => "--",
        "skull" or "present" => Rarity(category, v),
        _ => Math.Round(v).ToString(English),
    };

    /// <summary>A collectable type's best score as the original writes it: "--" for eggs and pumpkins, the whole number for skulls and presents, 5y or 3m.y (artifact and fossils), else as the total.</summary>
    public static string CollectableMax(string category, double v) => category switch
    {
        "easter_egg" or "pumpkin" => "--",
        "skull" or "present" => Math.Round(v).ToString(English),
        "artifact" or "recent_fossil" => Math.Round(v) + "y",
        "old_fossil" => Math.Round(v) + "m.y",
        _ => CollectableTotal(category, v),
    };

    static string Points(double v) => Math.Round(v) is var r && r == 1 ? "1 point" : r + " points";

    static string Rarity(string category, double v)
    {
        var r = Math.Round(v);
        var word = category == "skull"
            ? r switch { 5 => "Uncommon", 20 => "Rare", 50 => "Very Rare", 100 => "Ultra Rare", 666 => "Legendary", _ => "Common" }
            : r switch { <= 5 => "Common", <= 20 => "Rare", <= 50 => "Very Rare", <= 100 => "Ultra Rare", <= 1000 => "Legendary", _ => "Common" };
        return $"{Points(v)} ({word})";
    }

    /// <summary>12.3456</summary>
    public static string Score(double v) => v.ToString("0.0000", English);

    /// <summary>A number with a point, in every language.</summary>
    public static string Num(double v, string format) => v.ToString(format, English);

    /// <summary>A number as the server sent it (0, 6, 97.532): no fixed decimals.</summary>
    public static string Raw(double v) => v.ToString(English);

    /// <summary>A referral reward in words ("2,500 gm$, 250 em$, 1× Item"); "reward to be announced" while the operator has set none.</summary>
    public static string Reward(this IStringLocalizer l, ReferralReward? r)
    {
        if (r is not { Any: true }) return l["Referral.Tba"];
        List<string> parts = [];
        if (r.Gm > 0) parts.Add(Num(r.Gm, "#,##0") + " gm$");
        if (r.Em > 0) parts.Add(Num(r.Em, "#,##0") + " em$");
        parts.AddRange((r.Items ?? []).Select(i => $"{i.Count}× {i.Name}"));
        return string.Join(", ", parts);
    }

    /// <summary>The CLDR plural category of a whole number in a language (the interface languages only): One, Two, Few, Many or Other, the suffix of a plural string of the catalogue.</summary>
    public static string Plural(string language, long n) => language switch
    {
        "fr" or "pt-BR" => n is 0 or 1 ? "One" : "Other",
        "cs" => n == 1 ? "One" : n is >= 2 and <= 4 ? "Few" : "Other",
        "ru" => n % 10 == 1 && n % 100 != 11 ? "One" : n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14) ? "Few" : "Many",
        "pl" => n == 1 ? "One" : n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14) ? "Few" : "Many",
        "ro" => n == 1 ? "One" : n == 0 || n % 100 is >= 2 and <= 19 ? "Few" : "Other",
        "sl" => (n % 100) switch { 1 => "One", 2 => "Two", 3 or 4 => "Few", _ => "Other" },
        _ => n == 1 ? "One" : "Other",
    };

    /// <summary>"Play 3 more hours on Resurgence to access": the text of the greyed Donate entry and of the page below the threshold, in the plural form of the language.</summary>
    public static string PlayMore(this IStringLocalizer l, int hours) => l["Donate.Locked." + Plural(Languages.Current.Code, hours), hours];
}
