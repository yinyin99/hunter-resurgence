using System.Globalization;
using Microsoft.AspNetCore.Components;
using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>WP19: choosing a language saves it to the given launcher.json, becomes the process default and reloads the page. A real LauncherEnv, like LauncherServicesTests.</summary>
[Collection("ProcessState")]
public class LanguageSwitcherTests
{
    sealed class FakeNav : NavigationManager
    {
        public List<(string Uri, bool Force)> Navigations { get; } = [];

        public FakeNav() => Initialize("http://x/", "http://x/p");

        protected override void NavigateToCore(string uri, NavigationOptions options) => Navigations.Add((uri, options.ForceLoad));
    }

    [Fact]
    public void SetSavesTheChoiceSetsTheDefaultCulturesAndReloadsTheCurrentPage()
    {
        var (culture, ui) = (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture);
        using var temp = new TempDir("resurgence-test-");
        var path = Path.Combine(temp.Path, "launcher.json");
        try
        {
            var nav = new FakeNav();
            new LauncherLanguageSwitcher(new LauncherEnv(path), nav).Set("fr");

            Assert.Equal("fr", Prefs.Load(path).Language);
            Assert.Equal(("fr", "fr"), (CultureInfo.DefaultThreadCurrentCulture!.Name, CultureInfo.DefaultThreadCurrentUICulture!.Name));
            string? seen = null;
            var t = new Thread(() => seen = CultureInfo.CurrentUICulture.Name); // what Routes.razor sends on a reload
            t.Start();
            t.Join();
            Assert.Equal("fr", seen);
            Assert.Equal([("http://x/p", true)], nav.Navigations);
        }
        finally { (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture) = (culture, ui); }
    }

    // #1149
    [Fact]
    public void SetKeepsTheChoiceWhileAReaderHoldsTheFileAndLogsOnceWhenTheSaveFails()
    {
        var (culture, ui) = (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture);
        using var temp = new TempDir("resurgence-test-");
        var path = Path.Combine(temp.Path, "launcher.json");
        var log = new LauncherLog(Path.Combine(temp.Path, "launcher.log"));
        try
        {
            new Prefs { Language = "en" }.Save(path);
            var nav = new FakeNav();
            var switcher = new LauncherLanguageSwitcher(new LauncherEnv(path, log), nav);
            using (FileSwap.OpenRead(path)) switcher.Set("fr");
            Assert.Equal("fr", Prefs.Load(path).Language);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                switcher.Set("de"); // not saved: logged, nothing thrown into the page, the page still reloads in the new language
                switcher.Set("es");
            }
            Assert.Equal("fr", Prefs.Load(path).Language);
            Assert.Equal(3, nav.Navigations.Count);
            Assert.Single(File.ReadAllLines(log.FilePath), l => l.Contains("launcher.json was not saved"));
        }
        finally { (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture) = (culture, ui); }
    }

    // #947: the game's language follows the launcher's when the game has it; a pick in Game settings stays until the next switch
    [Fact]
    public void SetMakesTheGamesLanguageFollowWhenTheGameHasItAndLeavesItOtherwise()
    {
        var (culture, ui) = (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture);
        using var temp = new TempDir("resurgence-test-");
        var path = Path.Combine(temp.Path, "launcher.json");
        try
        {
            var switcher = new LauncherLanguageSwitcher(new LauncherEnv(path), new FakeNav());
            switcher.Set("de");
            Assert.Equal("de_DE", Prefs.Load(path).GameLanguage);
            var prefs = Prefs.Load(path);
            prefs.GameLanguage = "ru_RU";
            prefs.Save(path);
            new LauncherLanguageSwitcher(new LauncherEnv(path), new FakeNav()).Set("ja"); // stands for a language the game lacks (all 19 launcher languages exist in the game today): GameLanguage stays
            Assert.Equal(("ja", "ru_RU"), (Prefs.Load(path).Language, Prefs.Load(path).GameLanguage));
            new LauncherLanguageSwitcher(new LauncherEnv(path), new FakeNav()).Set("pt-BR");
            Assert.Equal("pt_BR", Prefs.Load(path).GameLanguage);
        }
        finally { (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture) = (culture, ui); }
    }
}
