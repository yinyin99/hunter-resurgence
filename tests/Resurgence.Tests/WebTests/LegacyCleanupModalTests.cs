using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Ui;
using Resurgence.Ui.Modals;
using Resurgence.Ui.Shell;

namespace Resurgence.Tests.WebTests;

/// <summary>The removal of the old connection setup (docs/launcher.md#removing-the-old-connection-setup): Settings' item while parts are left, the dialog's list and Windows' prompts, its result, and the removal that runs by itself after a session that connected directly.</summary>
public sealed class LegacyCleanupModalTests : UiContext
{
    sealed class Fake(string[] found, string[] refused) : ILegacyCleanupService
    {
        public IReadOnlyList<string> Found { get; private set; } = found;
        public string Folder => @"C:\Users\Hunter\AppData\Local\hunter-resurgence-play";
        public int Removals;
        public Task<LegacyRemoval> RemoveAsync()
        {
            Removals++;
            var r = new LegacyRemoval([.. Found.Except(refused)], [.. Found.Intersect(refused)]);
            Found = r.Refused;
            return Task.FromResult(r);
        }
    }

    Fake Use(string[] found, params string[] refused)
    {
        var fake = new Fake(found, refused);
        Services.AddSingleton<ILegacyCleanupService>(fake);
        return fake;
    }

    [Fact]
    public void SettingsHasTheItemOnlyWhileTheOldSetupIsOnThePc()
    {
        Use([]);
        Services.GetRequiredService<HostMode>().Launcher = true;
        Assert.Empty(Render<SettingsMenu>().FindAll("#legacy-cleanup"));
    }

    [Fact]
    public void SettingsOpensTheDialogAndCloseRemovesNothing()
    {
        var fake = Use(["ca"]);
        Services.GetRequiredService<HostMode>().Launcher = true;
        var item = Render<SettingsMenu>().Find("#legacy-cleanup");
        Assert.Equal("Remove the old connection setup", item.TextContent);
        item.Click();
        var modal = Services.GetRequiredService<ModalService>();
        Assert.Equal(typeof(LegacyCleanupModal), modal.Type);
        Render<LegacyCleanupModal>().Find("#legacy-close").Click();
        Assert.Equal(0, fake.Removals);
        Assert.Null(modal.Type);
    }

    [Fact]
    public void TheDialogListsWhatGoesAndWhatWindowsAsks()
    {
        Use(["hosts", "ca", "leaf"]);
        var cut = Render<LegacyCleanupModal>();
        Assert.Equal(["the game's server names in the Windows hosts file", "the certificate authority Hunter Resurgence local CA in your Windows trust list",
            @"its certificate and key (C:\Users\Hunter\AppData\Local\hunter-resurgence-play)"], cut.FindAll("li").Select(l => l.TextContent));
        Assert.Contains("Windows asks for administrator permission to edit the hosts file: choose Yes.", cut.Markup);
        Assert.Contains("Windows asks you to confirm deleting the certificate: choose Yes.", cut.Markup);
        Assert.Equal(["legacy-remove", "legacy-close"], cut.FindAll(".btn").Select(b => b.Id));
    }

    [Fact]
    public void WithoutTheHostsBlockAndTheAuthorityWindowsAsksNothing()
    {
        Use(["leaf"]);
        var cut = Render<LegacyCleanupModal>();
        Assert.DoesNotContain("Windows asks", cut.Markup);
    }

    [Fact]
    public void RemoveSaysItIsDone()
    {
        Use(["hosts", "ca", "leaf"]);
        var cut = Render<LegacyCleanupModal>();
        cut.Find("#legacy-remove").Click();
        Assert.Equal("The old connection setup is removed.", cut.Find("#legacy-result").TextContent);
        cut.Find("#legacy-ok").Click();
        Assert.Null(Services.GetRequiredService<ModalService>().Type);
    }

    [Fact]
    public void ARefusedPartIsNamedAndSaidToBeInert()
    {
        Use(["hosts", "ca", "leaf"], "ca");
        var cut = Render<LegacyCleanupModal>();
        cut.Find("#legacy-remove").Click();
        var line = cut.Find("#legacy-result").TextContent;
        Assert.StartsWith("Not removed (a Windows prompt was refused): the certificate authority Hunter Resurgence local CA in your Windows trust list. It does nothing any more", line);
        Assert.Contains("cannot sign anything (its key was destroyed when it was made) and is valid only for the game's old server names", line);
    }

    // #654: a session that connected directly runs the removal by itself through the start the launcher's pages make (GameStarted), once its exit is known, and opens no question of its own
    [Fact]
    public async Task ASessionThatConnectedDirectlyRemovesItByItselfAfterAStart()
    {
        var fake = Use(["hosts"]);
        var modal = Services.GetRequiredService<ModalService>();
        modal.GameStarted(Task.FromResult<GameExit?>(new GameExit(0, 1800, "steam", false, null, LegacyCleanup: true)));
        for (var i = 0; i < 200 && fake.Removals == 0; i++) await Task.Delay(10);
        Assert.Equal(1, fake.Removals);
        for (var i = 0; i < 200 && modal.Type is null; i++) await Task.Delay(10);
        Assert.Equal(typeof(GameStartedModal), modal.Type); // "Done hunting for now?", not a cleanup dialog
    }

    [Fact]
    public async Task AnyOtherSessionRemovesNothing()
    {
        var fake = Use(["hosts"]);
        var modal = Services.GetRequiredService<ModalService>();
        modal.GameStarted(Task.FromResult<GameExit?>(new GameExit(0, 1800, "steam", false, null)));
        for (var i = 0; i < 200 && modal.Type is null; i++) await Task.Delay(10);
        Assert.Equal(typeof(GameStartedModal), modal.Type);
        Assert.Equal(0, fake.Removals);
    }

    // the player closed the launcher and chose to close the game too: the exit that follows must not start a removal that dies with the launcher before any prompt
    [Fact]
    public async Task NoRemovalStartsWhileTheLauncherClosesTheGame()
    {
        var fake = Use(["hosts"]);
        var game = Services.GetRequiredService<RunningGame>();
        game.LauncherClosing = true;
        var modal = new ModalService(game, fake);
        modal.GameStarted(Task.FromResult<GameExit?>(new GameExit(0, 1800, "steam", false, null, LegacyCleanup: true)));
        for (var i = 0; i < 200 && modal.Type is null; i++) await Task.Delay(10);
        Assert.Equal(typeof(GameStartedModal), modal.Type);
        Assert.Equal(0, fake.Removals);
    }
}
