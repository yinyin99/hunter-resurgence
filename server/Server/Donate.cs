// The Donate page's settings (docs/server.md#donate): when the page opens for a player and where donations go. The website and the launcher read them with
// GET /account/donate and decide whether to show the menu entry and the page.
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public static class Donate
{
    /// <summary>`donate_min_hours` when the settings leave it out.</summary>
    public const long DefaultMinHours = 12;

    /// <summary>The settings that name a way to donate, besides the `donate_` prefix: four coins and a Ko-fi link.</summary>
    public static readonly string[] Ways = ["btc", "eth", "sol", "ltc", "kofi"];

    /// <summary>`donate_min_hours`: the hours played from which a player is offered the page; 0 is off for everyone.</summary>
    public static long MinHoursOf(JsonObject cfg) => cfg["donate_min_hours"] is JsonValue v && v.TryGetValue<long>(out var hours) ? hours : DefaultMinHours;

    /// <summary>A setting's value as a way to donate: a coin's address is letters and digits only (it is shown as text and encoded in a QR code), Ko-fi's an `https` link. Null: unset.</summary>
    public static string? Valid(string way, string? text) => text switch
    {
        null => null,
        _ when way == "kofi" && Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !text.Any(c => c is ' ' or '"' or '<' or '>') => text,
        _ when way != "kofi" && text.Length is >= 20 and <= 120 && text.All(char.IsAsciiLetterOrDigit) => text,
        _ => throw new InvalidDataException(way == "kofi" ? "donate_kofi: an https link" : $"donate_{way}: the address, 20 to 120 letters and digits"),
    };

    /// <summary>The page can show: the threshold is on (above 0) and at least one way is set. Without it the reply skips the player's statistics (a cache miss rebuilds them), as the page and its menu entry are off.</summary>
    public static bool Offered(JsonObject cfg) => MinHoursOf(cfg) > 0 && Ways.Any(way => cfg["donate_" + way] is not null);

    /// <summary>`GET /account/donate`: <c>{minHours, seconds, btc, eth, sol, ltc, kofi}</c>, the threshold, the time the player has played (as the profile's statistics show it) and each way's setting, null when unset.</summary>
    public static JsonObject Reply(JsonObject cfg, long seconds)
    {
        var reply = new JsonObject { ["minHours"] = MinHoursOf(cfg), ["seconds"] = seconds };
        foreach (var way in Ways) reply[way] = cfg["donate_" + way]?.DeepClone();
        return reply;
    }
}
