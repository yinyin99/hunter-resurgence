// The in-game pages' font, served by the server itself (docs/server.md, "The in-game pages load Roboto from this server"): Roboto's latin variable fonts (upright and italic, every weight in one file each,
// SIL Open Font License 1.1: the licence text is served beside them) that the pages used to load from Google. They are embedded in the server (`fonts/`), so no folder has to be deployed.
using System.Reflection;

namespace Resurgence.Server;

public static class GameFonts
{
    public const string Regular = "/static/font/roboto-latin.woff2", Italic = "/static/font/roboto-latin-italic.woff2", Licence = "/static/font/roboto-LICENSE.txt";

    /// <summary>The embedded file's bytes and Content-Type for a request path (the game web host's `/static/font/` files above); null for any other path.</summary>
    public static (byte[] Body, string Type)? Find(string path) =>
        path is Regular or Italic or Licence && Assembly.GetExecutingAssembly().GetManifestResourceStream("fonts/" + path[(path.LastIndexOf('/') + 1)..]) is { } s
            ? (Read(s), path == Licence ? "text/plain; charset=utf-8" : "font/woff2") : null;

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
