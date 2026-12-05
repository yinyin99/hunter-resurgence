using System.Text.RegularExpressions;
using Bunit;
using Resurgence.Ui.Pages;

namespace Resurgence.Tests.WebTests;

/// <summary>The mission items page's wide layout (website at 1920 x 1080, a large launcher window) and its narrow one (the launcher's 1280 x 760): the markup the layout hangs on, and the rules
/// of its style sheets. A component test renders no style, so the rules are read from the style sheets themselves; what they do on screen is the maintainer's check in a browser (ask-1277).</summary>
public sealed partial class MissionItemsLayoutTests : UiContext
{
    [Fact]
    public void ThePageMarksItselfWideAndTheItemsThePacksAndThePanelAreThreeBlocksOfTheTool()
    {
        var cut = Render<MissionItems>();

        Assert.Contains("page-wide", cut.Find("div.page-min").ClassList);  // the shell widens its column for it
        var blocks = cut.Find(".tool").Children;
        Assert.Equal(["SECTION.items", "SECTION.packs", "ASIDE.panel"], blocks.Select(b => $"{b.TagName}.{b.ClassName}"));
    }

    [Fact]
    public void ThePanelHoldsTheReservesTheKeyAndTheAgendaAndThePacksHoldNoneOfThem()
    {
        var cut = Render<MissionItems>();
        var panel = cut.Find(".tool > .panel");
        var packs = cut.Find(".tool > .packs");
        Assert.NotNull(panel.QuerySelector("fieldset.reserves"));
        Assert.NotNull(panel.QuerySelector(".key"));
        panel.QuerySelector("button[aria-expanded]")!.Click();
        Assert.NotNull(cut.Find(".tool > .panel .agenda"));  // the agenda opens in the panel, under its button
        Assert.Null(packs.QuerySelector(".reserves, .key, .agenda"));
        Assert.NotNull(packs.QuerySelector(".pack .boxes"));  // the packs are the grid of boxes
    }

    // the style sheets, read from the source tree (the tests run in bin/): top-level rules and the rules inside a media query, by its condition
    static readonly string Root = FindRoot();

    static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", "Ui", "Pages", "MissionItems.razor.css"))) return d.FullName;
        throw new FileNotFoundException("the repository's src/Ui/Pages/MissionItems.razor.css");
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)] private static partial Regex Comments();

    /// <summary>The declarations of every `selector { ... }` rule under `media` (null: not inside a media query), later rules over earlier ones.</summary>
    static Dictionary<string, Dictionary<string, string>> Rules(string file, string? media)
    {
        var css = Comments().Replace(File.ReadAllText(Path.Combine(Root, file)), "");
        var rules = new Dictionary<string, Dictionary<string, string>>();
        for (var i = 0; i < css.Length;)
        {
            var open = css.IndexOf('{', i);
            if (open < 0) break;
            var head = css[i..open].Trim();
            var close = Match(css, open);
            var body = css[(open + 1)..close];
            if (head.StartsWith("@media"))
            {
                if (media is not null && head == $"@media {media}")
                    foreach (var (sel, decls) in Rules(body)) Merge(rules, sel, decls);
            }
            else if (media is null && !head.StartsWith('@'))
                foreach (var sel in head.Split(',')) Merge(rules, sel.Trim(), Declarations(body));
            i = close + 1;
        }
        return rules;

        static Dictionary<string, Dictionary<string, string>> Rules(string css)
        {
            var r = new Dictionary<string, Dictionary<string, string>>();
            for (var i = 0; i < css.Length;)
            {
                var open = css.IndexOf('{', i);
                if (open < 0) break;
                var close = Match(css, open);
                foreach (var sel in css[i..open].Split(',')) Merge(r, sel.Trim(), Declarations(css[(open + 1)..close]));
                i = close + 1;
            }
            return r;
        }
    }

    static int Match(string css, int open)
    {
        for (int depth = 0, i = open; i < css.Length; i++)
            if (css[i] == '{') depth++;
            else if (css[i] == '}' && --depth == 0) return i;
        throw new FormatException("unbalanced braces");
    }

    static Dictionary<string, string> Declarations(string body) => body.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(d => d.Split(':', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0].Trim(), p => p[1].Trim());

    static void Merge(Dictionary<string, Dictionary<string, string>> rules, string selector, Dictionary<string, string> declarations)
    {
        if (!rules.TryGetValue(selector, out var have)) rules[selector] = have = [];
        foreach (var (k, v) in declarations) have[k] = v;
    }

    /// <summary>The tracks of a `grid-template-columns` value: `minmax(...)`, `repeat(...)` and plain sizes count one each.</summary>
    static int Tracks(string value) => Regex.Matches(value, @"(?:[a-z-]+\([^()]*(?:\([^()]*\)[^()]*)*\))|\S+").Count;

    const string Sheet = "src/Ui/Pages/MissionItems.razor.css";

    [Fact]
    public void TheToolHasTwoColumnsBelow1500PxAndThreeFrom1500PxWithThePanelInTheThird()
    {
        var narrow = Rules(Sheet, null);
        var wide = Rules(Sheet, "(min-width: 1500px)");

        Assert.Equal(2, Tracks(narrow[".tool"]["grid-template-columns"]));  // items | packs, the panel under the packs (the launcher's 1280 x 760 default)
        Assert.Equal("2", narrow[".panel"]["grid-column"]);
        Assert.Equal(3, Tracks(wide[".tool"]["grid-template-columns"]));  // items | packs | panel
        Assert.Equal("3", wide[".panel"]["grid-column"]);
        Assert.Equal(1, Tracks(Rules(Sheet, "(max-width: 900px)")[".tool"]["grid-template-columns"]));  // a very small window: one column
    }

    [Fact]
    public void TheWideLayoutFillsTheWindowsHeightAndTakesTheWidthForTheGridOfBoxes()
    {
        var wide = Rules(Sheet, "(min-width: 1500px)");

        Assert.Equal("sticky", wide[".items"]["position"]);  // the item list and the panel stay in view while the packs scroll
        Assert.Equal("sticky", wide[".panel"]["position"]);
        Assert.Contains("100vh", wide[".list"]["max-height"]);  // the list is as tall as the window, not the narrow layout's 70vh
        Assert.Contains("100vh", wide[".panel"]["max-height"]);
        Assert.True(wide[".panel"].ContainsKey("overflow-y"));  // a panel taller than the window scrolls by itself
        Assert.StartsWith("repeat(14,", wide[".boxes"]["grid-template-columns"]);  // 14 boxes a row: the longest pack has 14 missions, so no pack wraps
        Assert.DoesNotContain("14", Rules(Sheet, null)[".boxes"].GetValueOrDefault("grid-template-columns", ""));  // the narrow layout keeps its wrapping boxes
    }

    [Fact]
    public void TheShellWidensItsColumnForAPageWideFrom1500PxSoTheMenuAndThePageShareOneWidthAndTheSameBreakpoint()
    {
        var shell = Rules("src/Ui/Layouts/ShellLayout.razor.css", "(min-width: 1500px)");  // the page's breakpoint
        var column = shell[".shell:has(.page-wide)"]["--w-container"];

        Assert.Contains("100vw", column);
        Assert.Contains("2400px", column);
    }
}
