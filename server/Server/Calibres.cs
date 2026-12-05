using System.Text.RegularExpressions;

namespace Resurgence.Server;

/// <summary>The figures that name a calibre or a size in a game text (`.308`, `.45-70`, `9.3x62`, `2-6x32mm`), written one way so two spellings compare equal: a decimal comma is a point, `×` and a Cyrillic `х` are `x`,
/// spaces around the `x` and a unit `mm` (`мм`) are dropped. The leading point of a calibre stays: a text that lost it names no calibre any more.</summary>
public static partial class Calibres
{
    [GeneratedRegex(@"(?<![\w.])\.\d{2,3}(?:-\d+)?|(?<![\w.])(?:\d+-)?\d+(?:\.\d+)?x\d+(?:\.\d+)?", RegexOptions.CultureInvariant)]
    private static partial Regex Figure();

    [GeneratedRegex(@"(?<=\d)\s*x\s*(?=\d)", RegexOptions.CultureInvariant)]
    private static partial Regex AroundX();

    [GeneratedRegex(@"(?<=\d)\s*(?:mm|мм)", RegexOptions.CultureInvariant)]
    private static partial Regex Millimetres();

    /// <summary>The calibre figures of the text.</summary>
    public static HashSet<string> Of(string text) =>
        [.. Figure().Matches(Millimetres().Replace(AroundX().Replace(text.ToLowerInvariant().Replace('×', 'x').Replace('х', 'x').Replace(',', '.'), "x"), "")).Select(m => m.Value)];
}
