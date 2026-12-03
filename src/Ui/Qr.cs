using System.Text;
using QRCoder;

namespace Resurgence.Ui;

/// <summary>The QR code of a text as an inline SVG, drawn here from QRCoder's modules: no picture is fetched from a third party and none is stored.</summary>
public static class Qr
{
    /// <summary>The empty border around a code that readers need, in modules.</summary>
    public const int Quiet = 4;

    /// <summary>The dark modules of <paramref name="text"/>'s code (error correction M), row by row, without the empty border.</summary>
    public static bool[][] Modules(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var matrix = data.ModuleMatrix;  // with QRCoder's own border of Quiet modules
        var size = matrix.Count - 2 * Quiet;
        return [.. Enumerable.Range(Quiet, size).Select(y => Enumerable.Range(Quiet, size).Select(x => matrix[y][x]).ToArray())];
    }

    /// <summary>Black on white with the border, one path of horizontal runs (<c>M x y h n v1 h-n z</c>); it scales with its box.</summary>
    public static string Svg(string text)
    {
        var modules = Modules(text);
        var side = modules.Length + 2 * Quiet;
        var svg = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {side} {side}\" shape-rendering=\"crispEdges\" aria-hidden=\"true\"><rect width=\"{side}\" height=\"{side}\" fill=\"#fff\"/><path fill=\"#000\" d=\"");
        for (var y = 0; y < modules.Length; y++)
            for (var x = 0; x < modules.Length; x++)
            {
                if (!modules[y][x]) continue;
                var run = 1;
                while (x + run < modules.Length && modules[y][x + run]) run++;
                svg.Append($"M{x + Quiet} {y + Quiet}h{run}v1h-{run}z");
                x += run;
            }
        return svg.Append("\"/></svg>").ToString();
    }
}
