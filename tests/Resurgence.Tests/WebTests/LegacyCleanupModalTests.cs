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
        public int Fronts;
        public void BringLauncherToFront() => Fronts++;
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

    // #654: a session that connected directly explains the removal in a popup first (the launcher comes to the front), then removes by itself; the answer opens "Done hunting"
    async Task<(Fake Fake, ModalService Modal)> Qualifying(params string[] found)
    {
        var fake = Use(found);
        var modal = Services.GetRequiredService<ModalService>();
        modal.GameStarted(Task.FromResult<GameExit?>(new GameExit(0, 1800, "steam", false, null, LegacyCleanup: true)));
        for (var i = 0; i < 200 && modal.Type is null; i++) await Task.Delay(10);
        return (fake, modal);
    }

    [Fact]
    public async Task ASessionThatConnectedDirectlyExplainsTheRemovalBeforeAnyRemovalStarts()
    {
        var (fake, modal) = await Qualifying("hosts", "ca");
        Assert.Equal(typeof(LegacyNoticeModal), modal.Type);
        await Task.Delay(100);
        Assert.Equal((0, 1), (fake.Removals, fake.Fronts)); // nothing is removed yet, and the launcher was brought to the front
        var cut = Render<LegacyNoticeModal>(p => p.Add(x => x.Done, (TaskCompletionSource<bool>)modal.Parameters![nameof(LegacyNoticeModal.Done)]!));
        Assert.Equal("Removing the old connection setup", cut.Find("#notice-title").TextContent);
        Assert.Contains("If Windows asks you to confirm, press Yes.", cut.Find("p").TextContent);
    }

    [Theory]
    [InlineData("#notice-ok")]
    [InlineData("#notice-close")]
    public async Task OkAndTheCrossEachStartExactlyOneRemovalAndThenDoneHuntingOpens(string button)
    {
        var (fake, modal) = await Qualifying("hosts");
        Render<LegacyNoticeModal>(p => p.Add(x => x.Done, (TaskCompletionSource<bool>)modal.Parameters![nameof(LegacyNoticeModal.Done)]!)).Find(button).Click();
        for (var i = 0; i < 200 && modal.Type != typeof(GameStartedModal); i++) await Task.Delay(10);
        Assert.Equal(typeof(GameStartedModal), modal.Type);
        Assert.Equal(1, fake.Removals);
    }

    [Fact]
    public async Task EscapeAnswersThePopupToo()
    {
        var (fake, modal) = await Qualifying("hosts");
        Render<LegacyNoticeModal>(p => p.Add(x => x.Done, (TaskCompletionSource<bool>)modal.Parameters![nameof(LegacyNoticeModal.Done)]!)).Find(".notice").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        for (var i = 0; i < 200 && modal.Type != typeof(GameStartedModal); i++) await Task.Delay(10);
        Assert.Equal(1, fake.Removals);
    }

    // another dialog replacing the popup removes nothing (the marker is written by the removal, so the next qualifying session asks again), and the game's end still opens its own dialog
    [Fact]
    public async Task AnotherDialogReplacingThePopupRemovesNothingAndTheExitDialogStillOpens()
    {
        var (fake, modal) = await Qualifying("hosts");
        modal.Alert("something else");
        for (var i = 0; i < 200 && modal.Type != typeof(GameStartedModal); i++) await Task.Delay(10);
        Assert.Equal(typeof(GameStartedModal), modal.Type);
        Assert.Equal(0, fake.Removals);
    }

    // the game's end is the pending exit while the popup is open: a page built again shows the exit dialog (its report goes by itself once), it is not lost with the popup
    [Fact]
    public async Task APageBuiltAgainWhileThePopupIsOpenShowsTheExitDialogOnce()
    {
        var (fake, modal) = await Qualifying("hosts");
        Assert.NotNull(Services.GetRequiredService<RunningGame>().PendingExit);
        modal.Reshow();
        await Task.Delay(200);
        Assert.Equal(typeof(GameStartedModal), modal.Type);
        Assert.Equal(0, fake.Removals);
        Assert.NotNull(Services.GetRequiredService<RunningGame>().PendingExit);
    }

    // only the key and folder are left: Windows asks nothing, so no popup and no front window; they go at once
    [Fact]
    public async Task OnlyTheKeyAndFolderAreRemovedWithoutAPopup()
    {
        var (fake, modal) = await Qualifying("leaf");
        Assert.Equal(typeof(GameStartedModal), modal.Type);
        Assert.Equal((1, 0), (fake.Removals, fake.Fronts));
    }

    [Fact]
    public async Task NoPopupAndNoRemovalWithoutAnOldSetup()
    {
        var (fake, modal) = await Qualifying();
        Assert.Equal(typeof(GameStartedModal), modal.Type);
        Assert.Equal(0, fake.Removals);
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
