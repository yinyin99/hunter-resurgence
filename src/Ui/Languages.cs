namespace Resurgence.Ui;

/// <summary>The interface languages: one list for the launcher, the website and the pickers. Code is what is stored (launcher.json, ?lang=) and is also the culture of its Strings.&lt;code&gt;.resx.</summary>
public static class Languages
{
    public sealed record Language(string Code, string Name, string Flag);

    public static readonly Language[] All =
    [
        new("en", "English", "en"), new("fr", "Français", "fr"), new("de", "Deutsch", "de"),
        new("es", "Español", "es"), new("pt-BR", "Português (Brasil)", "br"), new("ru", "Русский", "ru"),
        new("it", "Italiano", "it"), new("nl", "Nederlands", "nl"), new("pl", "Polski", "pl"), new("pt-PT", "Português (Portugal)", "pt"), new("sv", "Svenska", "se"), new("da", "Dansk", "dk"), new("nb", "Norsk (bokmål)", "no"),
        new("fi", "Suomi", "fi"), new("cs", "Čeština", "cz"), new("hu", "Magyar", "hu"), new("ro", "Română", "ro"), new("sl", "Slovenščina", "si"), new("tr", "Türkçe", "tr"),
    ];

    /// <summary>The languages a host can name for a game: the interface languages (Spanish as "Español (España)") and spoken-only entries, with the regional Spanish and English next to theirs.</summary>
    public static readonly Language[] Host =
    [
        .. All.SelectMany(l => l.Code switch
        {
            "en" => new[] { l, new Language("en-GB", "English (UK)", "gb") },
            "es" => [l with { Name = "Español (España)" }, new Language("es-419", "Español (Latinoamérica)", "latam")],
            _ => [l],
        }),
        new("uk", "Українська", "ua"), new("zh", "中文", "cn"), new("ja", "日本語", "jp"), new("ko", "한국어", "kr"), new("el", "Ελληνικά", "gr"), new("bg", "Български", "bg"),
        new("hr", "Hrvatski", "hr"), new("sk", "Slovenčina", "sk"), new("lt", "Lietuvių", "lt"), new("lv", "Latviešu", "lv"), new("et", "Eesti", "ee"), new("sr", "Srpski", "rs"), new("ar", "العربية", "sa"),
    ];

    public static Language? Find(string? code) => All.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    public static Language? FindHost(string? code) => Host.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a game's language is the language of the launcher's <paramref name="current"/> one, by primary language: "es" and "es-419" are both Spanish, "en" and "en-GB" both English.</summary>
    public static bool SamePrimary(string? game, string current) =>
        !string.IsNullOrEmpty(game) && game.Split('-')[0].Equals(current.Split('-')[0], StringComparison.OrdinalIgnoreCase);

    /// <summary>The language of a culture or language tag ("de-AT" is German, bare "pt" is Brazilian Portuguese, "no"/"nn" are Norwegian bokmål); null when none fits.</summary>
    public static Language? Match(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return null;
        var primary = tag.Split('-', '_')[0];
        if (primary is "no" or "nn") primary = "nb";
        return Find(tag) ?? All.FirstOrDefault(l => l.Code.Split('-')[0].Equals(primary, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The language the page renders in (the launcher's current one); English when the culture is none of the 19.</summary>
    public static Language Current => Match(System.Globalization.CultureInfo.CurrentUICulture.Name) ?? All[0];

    /// <summary>The language the host form preselects: the host's last choice (a code of <see cref="Host"/>, null before it chose one), else <see cref="Current"/>.</summary>
    public static Language ForHosting(string? saved) => FindHost(saved) ?? FindHost(Current.Code)!;
}
