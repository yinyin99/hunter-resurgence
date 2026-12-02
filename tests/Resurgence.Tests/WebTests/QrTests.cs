using System.Text.RegularExpressions;
using Resurgence.Ui;

namespace Resurgence.Tests.WebTests;

public class QrTests
{
    [Fact]
    public void TheModulesAreASquareWithTheThreeFinderPatternsAtTheCorners()
    {
        var m = Qr.Modules("bc1q" + new string('b', 30));
        Assert.All(m, row => Assert.Equal(m.Length, row.Length));
        Assert.Equal(0, (m.Length - 21) % 4);  // 21 modules plus 4 per version
        foreach (var (top, left) in new[] { (0, 0), (0, m.Length - 7), (m.Length - 7, 0) })
        {
            Assert.All(Enumerable.Range(0, 7), i => Assert.True(m[top][left + i] && m[top + 6][left + i] && m[top + i][left] && m[top + i][left + 6]));  // the ring
            Assert.False(m[top + 1][left + 1] || m[top + 1][left + 5]);
            Assert.True(m[top + 3][left + 3]);  // the centre
        }
    }

    [Fact]
    public void TheSvgIsBlackRunsOnWhiteWithAFourModuleBorderAndNoOutsideReference()
    {
        var text = new string('x', 40);
        var svg = Qr.Svg(text);
        var side = Qr.Modules(text).Length + 2 * Qr.Quiet;

        Assert.Contains($"viewBox=\"0 0 {side} {side}\"", svg);
        Assert.DoesNotContain("href", svg);
        Assert.DoesNotContain("<image", svg);
        Assert.All(Regex.Matches(svg, @"M(\d+) (\d+)h(\d+)v1h-\3z"), m => Assert.True(int.Parse(m.Groups[1].Value) >= Qr.Quiet && int.Parse(m.Groups[1].Value) + int.Parse(m.Groups[3].Value) <= side - Qr.Quiet));
    }
}
