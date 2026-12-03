using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using Resurgence.Ui;

namespace Resurgence.Tests.WebTests;

public class TermsTests
{
    [Fact]
    public void AnEnglishTermIsTranslatedAndOthersStayAsTheyAre()
    {
        var old = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr");
        try
        {
            var l = TestLoc.Make();
            Assert.Equal("Bouquetin des Alpes", l.Term("Alpine Ibex"));
            Assert.Equal("Bouquetin des Alpes", l.Term("species", 19, "X"));
            Assert.Equal("Not a term", l.Term("Not a term"));
            Assert.Equal("X", l.Term("species", 999999, "X"));
        }
        finally { CultureInfo.CurrentUICulture = old; }
    }

    // the launch map draws a lodge's text by hand: a translation that dropped or moved a tag, or wrote another one, would show it wrong (or as plain text) in that language only
    [Fact]
    public void EveryLodgeTextOfEveryLanguageHasTheEnglishLineBreaksAndBoldAndNoOtherTag()
    {
        var rm = new ResourceManager("Resurgence.Ui.Strings", typeof(Strings).Assembly);
        Dictionary<string, string> Lodges(CultureInfo c) => rm.GetResourceSet(c, true, false)!.Cast<DictionaryEntry>()
            .Where(e => ((string)e.Key).StartsWith("Term.lodge.")).ToDictionary(e => (string)e.Key, e => (string)e.Value!);
        static string Tags(string text) => string.Join("", Regex.Matches(text, "<[^>]*>|[<>]").Select(m => m.Value));
        var english = Lodges(CultureInfo.InvariantCulture);
        Assert.Equal(24, english.Count);  // 2 lodges on each of the 12 reserves
        Assert.All(english.Values, v => Assert.Matches("^(<b>|</b>|<br/>)*$", Tags(v)));
        foreach (var language in Languages.All.Where(l => l.Code != "en"))
        {
            var texts = Lodges(CultureInfo.GetCultureInfo(language.Code));
            Assert.True(english.Keys.OrderBy(k => k).SequenceEqual(texts.Keys.OrderBy(k => k)), $"{language.Code}: the lodges it has a text for");
            foreach (var (key, text) in texts) Assert.True(Tags(english[key]) == Tags(text), $"{language.Code} {key}: its tags differ from the English ones");
        }
    }
}
