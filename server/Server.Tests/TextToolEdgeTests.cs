using System.Text.Json.Nodes;
using Resurgence.Server;

namespace Resurgence.Server.Tests;

/// <summary>The error paths of the page text and mission text tools and loaders: a file that is wrong is reported, never thrown at the operator or the server's start.</summary>
public class TextToolEdgeTests : IDisposable
{
    readonly string tmp = Directory.CreateTempSubdirectory("texttools").FullName;

    public void Dispose() => Directory.Delete(tmp, true);

    string Write(string name, string text)
    {
        var path = Path.Combine(tmp, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Theory]
    [InlineData("""hunterSetLocale({"a": "b"});""")]
    [InlineData("hunterSetLocale({\n\"a\": \"b\",\n\"c\": \"d\"\n});\n\n")]
    public void AScriptIsReadAsItsTexts(string script) => Assert.Equal("b", PageTexts.ReadScript(script)["a"]);

    [Theory]
    [InlineData("var x = 1;", "not a locale script")]
    [InlineData("""hunterSetLocale({"a": });""", "")]
    [InlineData("""hunterSetLocale({"a": "x", "a": "y"});""", "")]
    [InlineData("""hunterSetLocale({"a": 1});""", "not a flat JSON object of texts")]
    [InlineData("""hunterSetLocale({"a": {"b": "c"}});""", "not a flat JSON object of texts")]
    public void AScriptThatIsNotFlatTextsIsRefused(string script, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => PageTexts.ReadScript(script)).Message);

    [Fact]
    public void PageTextsWithAnUnreadableEnglishFileAreNoneAndTheLogSaysWhy()
    {
        Write("en.json", """["not", "an object"]""");
        var log = new StringWriter();
        var texts = PageTexts.Load(tmp, log);
        Assert.Contains("not a flat JSON object of texts: the pages keep the original's words", log.ToString());
        Assert.Equal("hunterSetLocale({\n\"a\": \"b\"\n});", texts.Merge("fr_fr", "hunterSetLocale({\n\"a\": \"b\"\n});"));
    }

    [Fact]
    public void AFrenchFileThatIsBrokenLeavesTheOriginalsWordsAndTheOthersLoad()
    {
        Write("en.json", """{"a": "Hello"}""");
        Write("fr.mt.json", "{ not json");
        Write("de.mt.json", """{"a": "Hallo"}""");
        var log = new StringWriter();
        var texts = PageTexts.Load(tmp, log);
        Assert.Contains("fr.mt.json is not read", log.ToString());
        var script = "hunterSetLocale({\n\"a\": \"Hello\"\n});";
        Assert.Equal("hunterSetLocale({\n\"a\": \"Hallo\"\n});", texts.Merge("de_de", script));
        Assert.Equal(script, texts.Merge("fr_fr", script));
    }

    [Fact]
    public void PageTextsBuildNamesTheScriptThatIsNotALocaleScript()
    {
        var locales = Path.Combine(tmp, "locales");
        Write("locales/en_us.js", "alert(1);");
        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.Equal(1, PageTextsTool.Run([Path.Combine(tmp, "texts"), "build", locales], output, error));
        Assert.Contains(Path.Combine(locales, "en_us.js") + ": not a locale script", error.ToString());
    }

    [Fact]
    public void ATextToolOnAFolderWithoutEnglishFileSaysSoAndFails()
    {
        foreach (var command in new[] { "check", "todo" })
        {
            var (output, error) = (new StringWriter(), new StringWriter());
            Assert.Equal(1, PageTextsTool.Run([Path.Combine(tmp, "none"), command], output, error));
            Assert.Contains("en.json", error.ToString());
            Assert.Equal(1, MissionTextsTool.Run([Path.Combine(tmp, "none"), command], output, error));
        }
    }

    [Fact]
    public void ACatalogueGroupAndACommunityMissionHaveTheirTextKeys()
    {
        var catalogue = JsonNode.Parse("""{"mission_groups": [{"id": 4, "title": "Group Four", "desc": "About four"}, {"id": 5, "title": "", "desc": null}]}""")!.AsObject();
        Assert.Equal([("g4.title", "Group Four"), ("g4.desc", "About four")], MissionTextsTool.CatalogueTexts(catalogue).Select(t => (t.Key, t.Value)));
        var facts = Facts.Parse("""{"format": 1, "events": {"spring": {"community": [{"id": 3, "title": "Cull the pests"}, {"id": 4, "title": " "}]}}}""");
        Assert.Equal([("cspring.3.title", "Cull the pests")], MissionTextsTool.EnglishTexts(new JsonObject(), facts).Select(t => (t.Key, t.Value)));
    }
}
