// Files the in-game pages used to load from third-party hosts, served by the server itself (docs/server.md, "The in-game pages load Roboto from this server" and "...Leaflet's style sheet"): Roboto's latin variable fonts
// (upright and italic, every weight in one file each, SIL Open Font License 1.1) and Leaflet 0.7.1's style sheet with its two pictures (BSD 2-clause); each family with its licence text. Embedded in the server (`fonts/`, `leaflet/`),
// so no folder has to be deployed.
using System.Reflection;

namespace Resurgence.Server;

public static class GameAssets
{
    public const string Regular = "/static/font/roboto-latin.woff2", Italic = "/static/font/roboto-latin-italic.woff2", Licence = "/static/font/roboto-LICENSE.txt";
    /// <summary>The folder of Leaflet's style sheet: its pictures are `images/layers.png` and `images/layers-2x.png` below it, as the style sheet names them.</summary>
    public const string LeafletFolder = "/static/leaflet/0.7.1/";
    public const string LeafletCss = LeafletFolder + "leaflet.css";

    static readonly Dictionary<string, (string Resource, string Type)> Files = new()
    {
        [Regular] = ("fonts/roboto-latin.woff2", "font/woff2"), [Italic] = ("fonts/roboto-latin-italic.woff2", "font/woff2"), [Licence] = ("fonts/roboto-LICENSE.txt", "text/plain; charset=utf-8"),
        [LeafletCss] = ("leaflet/leaflet.css", "text/css"), [LeafletFolder + "images/layers.png"] = ("leaflet/layers.png", "image/png"),
        [LeafletFolder + "images/layers-2x.png"] = ("leaflet/layers-2x.png", "image/png"), [LeafletFolder + "LICENSE.txt"] = ("leaflet/LICENSE.txt", "text/plain; charset=utf-8"),
    };

    /// <summary>The embedded file's bytes and Content-Type for a request path on the game web host; null for any other path.</summary>
    public static (byte[] Body, string Type)? Find(string path) =>
        Files.TryGetValue(path, out var file) && Assembly.GetExecutingAssembly().GetManifestResourceStream(file.Resource) is { } s ? (Read(s), file.Type) : null;

    static byte[] Read(Stream s)
    {
        using (s)
        {
            var bytes = new byte[s.Length];
            s.ReadExactly(bytes);
            return bytes;
        }
    }
}
