using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

/// <summary>#1342: Play with extra files in the game folder opens the dialog before the start; Move them and Start anyway let the start go on, Escape (a click beside the dialog is the same close) and a refused move do not.</summary>
public sealed class ModsAtPlayTests : UiContext
{
    sealed class Lines : ILogger<MockLauncherBridge>
    {
        public List<string> Seen { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Seen.Add(formatter(state, exception));
    }

    readonly Lines log = new();

    /// <summary>The play gate with the mock <paramref name="mock"/>; the dialog it opened rendered as the host would.</summary>
    (Task<bool> Gate, IRenderedComponent<ModsAtPlayDialog>? Dialog, ModalService Modal) Play(string? mock)
    {
        Services.AddSingleton<ILauncherBridge>(new MockLauncherBridge(log, mock));
        var modal = Services.GetRequiredService<ModalService>();
        var gate = modal.ModsFirst(Services.GetRequiredService<ILauncherBridge>());
        SpinWait.SpinUntil(() => gate.IsCompleted || modal.Type is not null, TimeSpan.FromSeconds(5)); // the folder is read off the UI thread
        if (gate.IsCompleted) return (gate, null, modal);
        Assert.Equal(typeof(ModsAtPlayDialog), modal.Type);
        return (gate, Render<ModsAtPlayDialog>(p => p.Add(x => x.Mods, (ModFiles)modal.Parameters![nameof(ModsAtPlayDialog.Mods)]!).Add(x => x.Done, (TaskCompletionSource<bool>)modal.Parameters![nameof(ModsAtPlayDialog.Done)]!)), modal);
    }

    [Fact]
    public async Task WithoutExtraFilesThereIsNoDialogAndTheStartGoesOn()
    {
        var (gate, dialog, modal) = Play(null);
        Assert.True(await gate.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(dialog);
        Assert.Null(modal.Type);
    }

    [Fact]
    public async Task TheDialogNamesTheFilesAndMoveThemMovesThemAndStartsTheGame()
    {
        var (gate, dialog, modal) = Play("mods:play");
        Assert.False(gate.IsCompleted); // nothing starts before the answer
        Assert.Equal("These files are not part of the game:", dialog!.Find(".message").TextContent);
        Assert.Equal(["d3d9.dll", "winmm.dll", "thlocal.asi – breaks the game's pages", "thnetlog.asi", "thpatch.asi"], dialog.FindAll(".files li").Select(li => li.TextContent));
        Assert.Equal(["mods-move", "mods-anyway"], dialog.FindAll(".actions .btn").Select(b => b.Id));
        Assert.Equal("mods-move", dialog.Find(".btn-primary").Id);

        dialog.Find("#mods-move").Click();

        Assert.True(await gate.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(["move mod files", "extra files at play: moved"], log.Seen);
        Assert.Null(modal.Type);
    }

    [Fact]
    public async Task StartAnywayMovesNothingAndStartsTheGame()
    {
        var (gate, dialog, modal) = Play("mods:play");
        dialog!.Find("#mods-anyway").Click();

        Assert.True(await gate.WaitAsync(TimeSpan.FromSeconds(5)));
        await DisposeComponentsAsync(); // the dialog is gone: an answered one is not logged as closed
        Assert.Equal(["extra files at play: start anyway"], log.Seen);
        Assert.Null(modal.Type);
    }

    [Fact]
    public async Task DontAskAgainIsPassedOnWithStartAnywayAndTheNextPlayDoesNotAsk()
    {
        var (gate, dialog, _) = Play("mods:play");
        dialog!.Find("#mods-never").Change(true);
        dialog.Find("#mods-anyway").Click();
        Assert.True(await gate.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(["extra files at play: start anyway, don't ask again"], log.Seen);

        var bridge = Services.GetRequiredService<ILauncherBridge>();
        Assert.Equal(["d3d9.dll", "winmm.dll", "thlocal.asi", "thnetlog.asi", "thpatch.asi"], bridge.IgnoredMods);
        Assert.True(await Services.GetRequiredService<ModalService>().ModsFirst(bridge).WaitAsync(TimeSpan.FromSeconds(5)));
        bridge.AskModsAgain();
        Assert.Null(bridge.IgnoredMods);
        Assert.False(Services.GetRequiredService<ModalService>().ModsFirst(bridge).IsCompleted);
    }

    // a move answers, never a start: not a checked box either
    [Fact]
    public async Task MoveThemNeverRemembersTheBox()
    {
        var (gate, dialog, _) = Play("mods:play");
        dialog!.Find("#mods-never").Change(true);
        dialog.Find("#mods-move").Click();
        Assert.True(await gate.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(Services.GetRequiredService<ILauncherBridge>().IgnoredMods);
    }

    [Fact]
    public async Task EscapeStartsNothingAndMovesNothingAndABackdropClickClosesToo()
    {
        var (gate, dialog, modal) = Play("mods:play");
        Assert.True(modal.ClosesOnBackdrop);
        dialog!.Find(".mods").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });

        Assert.False(await gate.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(modal.Type);
        await DisposeComponentsAsync(); // the dialog is gone: the close is logged, nothing moved or started
        Assert.Equal(["extra files at play: closed"], log.Seen);
    }

    // a file in use refuses the move as in "The game closed right away": the reason is shown, the dialog stays, the game does not start behind the player's back
    [Fact]
    public async Task AFileInUseRefusesTheMoveAndNothingStarts()
    {
        var (gate, dialog, modal) = Play("mods:playlocked");
        dialog!.Find("#mods-move").Click();

        Assert.Equal("d3d9.dll is in use. Close the program using it and try again.", dialog.Find("#mods-error").TextContent);
        Assert.False(gate.IsCompleted);
        Assert.Equal(typeof(ModsAtPlayDialog), modal.Type);
        Assert.Equal(["move mod files"], log.Seen); // no answer is recorded for a move that did not happen

        dialog.Find(".mods").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        Assert.False(await gate.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    // the one file marked as breaking the game's pages: its list item is marked, by name, in no other set
    [Fact]
    public void ThlocalAsiIsNamedAsTheFileThatBreaksThePages()
    {
        var (_, pack, _) = Play("mods:play");
        Assert.Equal(["d3d9.dll", "winmm.dll", "thlocal.asi – breaks the game's pages", "thnetlog.asi", "thpatch.asi"], pack!.FindAll(".files li").Select(li => li.TextContent));
    }

    [Fact]
    public void NoOtherSetGetsThatLine()
    {
        var (_, one, _) = Play("mods:playone");
        Assert.Empty(one!.FindAll(".files .bad"));
    }

    [Fact]
    public void D3d9DllAloneIsAskedAboutToo()
    {
        var (_, dialog, _) = Play("mods:playone");
        Assert.Equal(["d3d9.dll"], dialog!.FindAll(".files li").Select(li => li.TextContent));
    }

    // the sign-up page's Launch button starts the first tutorial: it asks about the files like every other Play, and nothing starts before the answer
    [Fact]
    public void TheSignUpLaunchButtonAsksBeforeItStartsTheTutorial()
    {
        Services.AddSingleton<ILauncherBridge>(new MockLauncherBridge(log, "mods:play"));
        var modal = Services.GetRequiredService<ModalService>();
        var signup = Render<Ui.Pages.Signup.Page4>();
        signup.WaitForAssertion(() => Assert.False(signup.Find(".su-btn.large").HasAttribute("disabled")));

        signup.Find(".su-btn.large").Click();

        signup.WaitForAssertion(() => Assert.Equal(typeof(ModsAtPlayDialog), modal.Type));
        Assert.DoesNotContain(log.Seen, l => l.StartsWith("start game"));
        modal.Close(); // Escape: the player backs out
        signup.WaitForAssertion(() => Assert.False(signup.Find(".su-btn.large").HasAttribute("disabled")));
        Assert.DoesNotContain(log.Seen, l => l.StartsWith("start game"));
    }
}
