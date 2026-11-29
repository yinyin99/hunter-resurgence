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

    [Fact]
    public void TheFolderButtonOpensTheGameFolderWindowAndTheSteamBoxIsChecked()
    {
        var cut = Render<GameSettingsModal>();
        Assert.True(cut.Find("#start_with_steam").HasAttribute("checked"));
        cut.Find("#game-folder").Click();
        Assert.Equal(typeof(GameFolderModal), Services.GetRequiredService<ModalService>().Type);
    }

    // #654: the old connection setup is offered only where the player kit exists (not on the website, nor in a launcher without it), and saved with the other settings
    [Fact]
    public void WithoutTheKitThereIsNoOldConnectionBox() => Assert.Empty(Render<GameSettingsModal>().FindAll("#old_connection"));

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

    // the tutorial's graphics dialog saves the same options: what it does not show (the two launcher boxes) stays as it was
    [Fact]
    public async Task ATutorialSaveKeepsTheLauncherBoxes()
    {
        var service = Services.GetRequiredService<IGameSettingsService>();
        await service.SaveAsync((await service.ReadAsync()).Options with { OldConnection = true, StartWithSteam = false });
        var cut = Render<TutorialDialog>();
        cut.Find("form").Submit();
        var saved = (await service.ReadAsync()).Options;
        Assert.True(saved.OldConnection);
        Assert.False(saved.StartWithSteam);
    }

    sealed class WithKit : IKitService
    {
        public bool Available => true;
        public string? Problem => null;
        public Task<KitPlan?> StartAsync() => Task.FromResult<KitPlan?>(null);
        public KitPlan Plan() => throw new NotSupportedException();
        public Task<Result> SetUpAsync() => Task.FromResult(Result.Success);
        public Task<Result> RemoveAsync() => Task.FromResult(Result.Success);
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
