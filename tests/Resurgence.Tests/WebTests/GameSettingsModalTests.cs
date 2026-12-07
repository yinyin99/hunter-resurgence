using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Bunit;
using Resurgence.Ui.Modals;
using Resurgence.Ui;

namespace Resurgence.Tests.WebTests;

public sealed class GameSettingsModalTests : UiContext
{
    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", true)]
    public void TheMemoryWarningShowsOnlyOnHighTextures(string quality, bool warning)
    {
        var cut = Render<GameSettingsModal>();
        cut.Find("#texture_quality").Change(quality);
        Assert.Equal(warning ? 1 : 0, cut.FindAll("#highQualityTextureWarning").Count);
    }

    // #1342: the row that undoes the dialog's "Don't ask again for these files" shows only while a set is ignored
    [Fact]
    public void TheAskAgainRowIsNotThereWithoutIgnoredFiles() => Assert.Empty(Render<GameSettingsModal>().FindAll("#mods-ignored"));

    // Ask again forgets the set at once
    [Fact]
    public void TheAskAgainRowShowsTheIgnoredFilesAndForgetsThemAtOnce()
    {
        var bridge = new Resurgence.Services.Mocks.MockLauncherBridge(Microsoft.Extensions.Logging.Abstractions.NullLogger<Resurgence.Services.Mocks.MockLauncherBridge>.Instance, "mods:ignored");
        Services.AddSingleton<ILauncherBridge>(bridge);
        var cut = Render<GameSettingsModal>();
        Assert.Equal("Not asked again before a start about: d3d9.dll, winmm.dll, thlocal.asi, thnetlog.asi, thpatch.asi.", cut.Find("#mods-ignored small").TextContent);

        cut.Find("#mods-ask").Click();
        Assert.Empty(cut.FindAll("#mods-ignored"));
        Assert.Null(bridge.IgnoredMods);
    }

    [Fact]
    public void TheFolderButtonOpensTheGameFolderWindowAndTheSteamBoxIsChecked()
    {
        var cut = Render<GameSettingsModal>();
        Assert.True(cut.Find("#start_with_steam").HasAttribute("checked"));
        cut.Find("#game-folder").Click();
        Assert.Equal(typeof(GameFolderModal), Services.GetRequiredService<ModalService>().Type);
    }

    // #654: the old connection setup is offered where the player kit exists, and saved with the other settings
    [Fact]
    public async Task WithTheKitTheOldConnectionBoxIsOfferedAndSaved()
    {
        Services.AddSingleton<IKitService>(new WithKit());
        var cut = Render<GameSettingsModal>();
        Assert.False(cut.Find("#old_connection").HasAttribute("checked"));
        cut.Find("#old_connection").Change(true);
        cut.Find(".btn-primary").Click();
        Assert.True((await Services.GetRequiredService<IGameSettingsService>().ReadAsync()).Options.OldConnection);
    }

    // #1271: the box is checked by default and saved with the other settings
    [Fact]
    public async Task TheMinimizeLauncherBoxIsCheckedByDefaultAndSaved()
    {
        var cut = Render<GameSettingsModal>();
        Assert.True(cut.Find("#minimize_launcher").HasAttribute("checked"));
        cut.Find("#minimize_launcher").Change(false);
        cut.Find(".btn-primary").Click();
        Assert.False((await Services.GetRequiredService<IGameSettingsService>().ReadAsync()).Options.MinimizeLauncher);
    }

    // the tutorial's graphics dialog saves the same options: what it does not show (the launcher boxes) stays as it was
    [Fact]
    public async Task ATutorialSaveKeepsTheLauncherBoxes()
    {
        var service = Services.GetRequiredService<IGameSettingsService>();
        await service.SaveAsync((await service.ReadAsync()).Options with { OldConnection = true, StartWithSteam = false, MinimizeLauncher = false });
        var cut = Render<TutorialDialog>();
        cut.Find("form").Submit();
        var saved = (await service.ReadAsync()).Options;
        Assert.True(saved.OldConnection);
        Assert.False(saved.StartWithSteam);
        Assert.False(saved.MinimizeLauncher);
    }

    // #654: "Remove the setup" says what is removed and what the game does then, by the decision its next start makes (the official servers are closed)
    [Theory]
    [InlineData(true, "The game keeps connecting to the community server directly.")]
    [InlineData(false, "The game cannot connect until you set up again.")]
    public void RemovingTheSetupSaysWhatTheGameDoesThen(bool direct, string then)
    {
        Services.AddSingleton<IKitService>(new WithKit { Direct = direct });
        Services.GetRequiredService<HostMode>().Launcher = true;
        var modal = Services.GetRequiredService<ModalService>();
        var menu = Render<Ui.Shell.SettingsMenu>();
        menu.FindAll("a").Single(a => a.TextContent == "Remove the setup").Click();
        menu.WaitForAssertion(() => Assert.Equal($"Remove the setup? The hosts block, the certificate authority and the certificate are removed. {then}", modal.Parameters?["Text"]));
        ((TaskCompletionSource<bool>)modal.Parameters!["Answer"]!).SetResult(true);
        menu.WaitForAssertion(() => Assert.Equal($"Removed the hosts block, the certificate authority and the certificate. {then}", modal.Parameters?["Text"]));
    }

    /// <summary>A launcher with the player kit (an https server): its setup window opens with an empty plan.</summary>
    internal sealed class WithKit : IKitService
    {
        public bool Available => true;
        public string? Problem => null;
        public Task<KitPlan?> StartAsync() => Task.FromResult<KitPlan?>(null);
        public KitPlan Plan() => new([], "ca", "folder", "hosts", null);
        public Task<Result> SetUpAsync() => Task.FromResult(Result.Success);
        public Task<Result> RemoveAsync() => Task.FromResult(Result.Success);
        /// <summary>The next start's connection: direct, else the old setup.</summary>
        public bool Direct { get; set; }
        public Task<bool> DirectAsync() => Task.FromResult(Direct);
    }

    // #810: Borderless (the default) runs at the screen's size, so the resolution list shows only in the other modes
    [Fact]
    public void TheResolutionListShowsOnlyOutsideBorderless()
    {
        var cut = Render<GameSettingsModal>();
        Assert.Equal("Borderless", cut.Find("#window_mode").GetAttribute("value"));
        Assert.Empty(cut.FindAll("#display_mode"));
        cut.Find("#window_mode").Change("Windowed");
        Assert.Single(cut.FindAll("#display_mode"));
    }

    // #825: the game's language by its own name, English by default, saved with the other settings; the units are the signed-in player's
    [Fact]
    public async Task TheGameLanguageListsTheGamesLanguagesByTheirOwnNameAndIsSaved()
    {
        var cut = Render<GameSettingsModal>();
        var options = cut.FindAll("#game_language option");
        Assert.Equal(22, options.Count);
        Assert.Contains(options, o => o.GetAttribute("value") == "fr_FR" && o.TextContent == "Français");
        Assert.Equal("en_US", cut.Find("#game_language").GetAttribute("value"));
        cut.Find("#game_language").Change("fr_FR");
        cut.Find(".btn-primary").Click();
        Assert.Equal("fr_FR", await Services.GetRequiredService<IGameSettingsService>().LanguageAsync());
    }

    // the language the player did not touch is not saved: it keeps following the launcher's language
    [Fact]
    public void AnUntouchedGameLanguageIsNotSaved()
    {
        var spy = new LanguageSpy(new Resurgence.Services.Mocks.MockGameSettingsService(Microsoft.Extensions.Logging.Abstractions.NullLogger<Resurgence.Services.Mocks.MockGameSettingsService>.Instance));
        Services.AddSingleton<IGameSettingsService>(spy);
        var cut = Render<GameSettingsModal>();
        cut.Find(".btn-primary").Click();
        Assert.Empty(spy.Saved);
        cut.Find("#game_language").Change("fr_FR");
        cut.Find(".btn-primary").Click();
        Assert.Equal(["fr_FR"], spy.Saved);
    }

    // #1320: the dialog says which language the game starts in, as the list stands, and that some of the game's own texts stay English
    [Fact]
    public void TheDialogNamesTheLanguageTheGameWillStartIn()
    {
        var cut = Render<GameSettingsModal>();
        Assert.Contains("English", cut.Find("#game_language_note").TextContent);
        cut.Find("#game_language").Change("fr_FR");
        Assert.Contains("Français", cut.Find("#game_language_note").TextContent);
    }

    sealed class LanguageSpy(IGameSettingsService inner) : IGameSettingsService
    {
        public List<string> Saved { get; } = [];
        public Task<GameSettings> ReadAsync() => inner.ReadAsync();
        public Task<Result> SaveAsync(GameOptions options) => inner.SaveAsync(options);
        public Task<bool> FirstStartAsync() => inner.FirstStartAsync();
        public Task<string> LanguageAsync() => inner.LanguageAsync();
        public Task SetLanguageAsync(string code) { Saved.Add(code); return inner.SetLanguageAsync(code); }
        public Task<string?> HostLanguageAsync() => inner.HostLanguageAsync();
        public Task SetHostLanguageAsync(string code) => inner.SetHostLanguageAsync(code);
    }

    [Fact]
    public void TheUnitsAreOfferedToASignedInPlayer() =>
        Assert.Equal(["False", "True"], Render<GameSettingsModal>().FindAll("#units option").Select(o => o.GetAttribute("value")));  // the mock session is signed in

    // the time zone of the pages' times: "Automatic (browser)" then the browser's zones, saved on the account only when it was changed
    [Fact]
    public void TheTimeZoneIsAutomaticOrOneOfTheBrowsersZonesAndIsSavedOnlyWhenChanged()
    {
        JSInterop.SetupModule("./_content/Resurgence.Ui/shell.js").Setup<string[]>("timeZones").SetResult(["UTC", "Europe/Paris", "Asia/Tokyo"]);
        var account = Services.GetRequiredService<IAccountService>();
        var saved = 0;
        account.Changed += () => saved++;
        var cut = Render<GameSettingsModal>();
        Assert.Equal(["", "UTC", "Europe/Paris", "Asia/Tokyo"], cut.FindAll("#time_zone option").Select(o => o.GetAttribute("value")));
        Assert.Equal("Automatic (browser)", cut.Find("#time_zone option").TextContent);

        cut.Find(".btn-primary").Click();
        Assert.Equal(0, saved);  // nothing changed: nothing sent
        cut.Find("#time_zone").Change("Europe/Paris");
        cut.Find(".btn-primary").Click();
        Assert.Equal(1, saved);
    }

    // #1497: the labels show the date and time now in the pages' time zone (Tokyo is a day ahead of the Pacific, so a label in UTC would show); the minute may turn while the test runs
    static readonly TimeZoneInfo Tokyo = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo");

    static IEnumerable<string> Labels(IRenderedComponent<GameSettingsModal> cut, string select) => cut.FindAll($"#{select} option").Select(o => o.TextContent);

    // three date formats, each labelled with today's date in it, saved only when changed
    [Fact]
    public void TheDateFormatIsOneOfThreeLabelledWithTodayInThePagesZoneAndIsSavedOnlyWhenChanged()
    {
        var account = Services.GetRequiredService<IAccountService>();
        var saved = 0;
        account.Changed += () => saved++;
        var before = Fmt.Local(DateTime.UtcNow, Tokyo);
        var cut = Render<GameSettingsModal>(p => p.AddCascadingValue("Zone", Tokyo));
        var after = Fmt.Local(DateTime.UtcNow, Tokyo);
        Assert.Equal(DisplayFormats.Dates, cut.FindAll("#date_format option").Select(o => o.GetAttribute("value")));
        foreach (var (format, label) in DisplayFormats.Dates.Zip(Labels(cut, "date_format")))
            Assert.Contains(label, new[] { Fmt.Date(before, format), Fmt.Date(after, format) });

        cut.Find(".btn-primary").Click();
        Assert.Equal(0, saved);  // nothing changed: nothing sent
        cut.Find("#date_format").Change("dd/MM/yyyy");
        cut.Find(".btn-primary").Click();
        Assert.Equal(1, saved);
    }

    // two time formats, each labelled with the time now, saved only when changed, the row after Date format
    [Fact]
    public void TheTimeFormatIs24HoursOrTwelveInThePagesZoneAndIsSavedOnlyWhenChanged()
    {
        var account = Services.GetRequiredService<IAccountService>();
        var saved = 0;
        account.Changed += () => saved++;
        var before = Fmt.Local(DateTime.UtcNow, Tokyo);
        var cut = Render<GameSettingsModal>(p => p.AddCascadingValue("Zone", Tokyo));
        var after = Fmt.Local(DateTime.UtcNow, Tokyo);
        Assert.Equal(DisplayFormats.Times, cut.FindAll("#time_format option").Select(o => o.GetAttribute("value")));
        foreach (var (format, label) in DisplayFormats.Times.Zip(Labels(cut, "time_format")))
            Assert.Contains(label, new[] { Fmt.Time(before, format), Fmt.Time(after, format) });
        var rows = cut.FindAll(".row > span").Select(s => s.TextContent).ToList();
        Assert.Equal(["Time zone", "Date format", "Time format"], rows.SkipWhile(t => t != "Time zone").Take(3));

        cut.Find(".btn-primary").Click();
        Assert.Equal(0, saved);  // nothing changed: nothing sent
        cut.Find("#time_format").Change("h:mm tt");
        cut.Find(".btn-primary").Click();
        Assert.Equal(1, saved);
    }

    [Fact]
    public async Task ASignedOutPlayerHasNoUnits()
    {
        var session = new Resurgence.Services.Mocks.MockSessionService();
        await session.SignOutAsync();
        Services.AddSingleton<ISessionService>(session);
        Assert.Empty(Render<GameSettingsModal>().FindAll("#units"));
    }

    [Fact]
    public void TheExtendedAudioRowShowsWithItsNoteWhenTheFileHasTheLine()
    {
        var cut = Render<GameSettingsModal>();  // the mock has the switch
        Assert.Single(cut.FindAll("#extended_audio"));
        Assert.Contains("250 MB", cut.Find("#extended_audio_note").TextContent);
        Assert.Contains("30 MB", cut.Find("#extended_audio_note").TextContent);
    }

    [Fact]
    public async Task TheExtendedAudioRowIsHiddenWithoutTheLine()
    {
        var inner = new Resurgence.Services.Mocks.MockGameSettingsService(Microsoft.Extensions.Logging.Abstractions.NullLogger<Resurgence.Services.Mocks.MockGameSettingsService>.Instance);
        Services.AddSingleton<IGameSettingsService>(new NoAudio(inner, await inner.ReadAsync()));
        Assert.Empty(Render<GameSettingsModal>().FindAll("#extended_audio"));
    }

    sealed class NoAudio(IGameSettingsService inner, GameSettings read) : IGameSettingsService
    {
        public Task<GameSettings> ReadAsync() => Task.FromResult(read with { Options = read.Options with { ExtendedAudio = null } });
        public Task<Result> SaveAsync(GameOptions options) => inner.SaveAsync(options);
        public Task<bool> FirstStartAsync() => inner.FirstStartAsync();
        public Task<string> LanguageAsync() => inner.LanguageAsync();
        public Task SetLanguageAsync(string code) => inner.SetLanguageAsync(code);
        public Task<string?> HostLanguageAsync() => inner.HostLanguageAsync();
        public Task SetHostLanguageAsync(string code) => inner.SetHostLanguageAsync(code);
    }
}
