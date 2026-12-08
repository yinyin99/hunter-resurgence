using Resurgence.Services;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

public class ModalOffersTests
{
    sealed class Steam(bool due) : ISteamOptionService
    {
        public Task<SteamOptionInfo> ReadAsync() => Task.FromResult(new SteamOptionInfo("", true, true, null, false, false));
        public Task<(Result Result, bool Restarted)> SetAsync() => Task.FromResult((Result.Success, false));
        public Task<bool> DueAsync() => Task.FromResult(due);
        public void NotAgain() { }
    }

    sealed class Cleanup(OldSetup? found) : ICleanupService
    {
        public Task<OldSetup?> FindAsync() => Task.FromResult(found);
        public Task<Result> CleanAsync(OldSetup f) => Task.FromResult(Result.Success);
    }

    static void Await(Func<bool> condition) => Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)));

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, typeof(SteamOptionModal))]
    public async Task WithNothingLeftSteamsDialogOpensWhenItIsDue(bool due, Type? shown)
    {
        var modal = new ModalService();
        await modal.OfferCleanupAsync(new Cleanup(null), new Steam(due));
        Assert.Equal(shown, modal.Type);
    }

    [Fact]
    public async Task SteamsDialogNeverReplacesAnotherDialog()
    {
        var modal = new ModalService();
        modal.Alert("something else");
        await modal.OfferCleanupAsync(new Cleanup(null), new Steam(true));
        Assert.Equal(typeof(AlertDialog), modal.Type);
    }

    [Fact]
    public async Task WhatAnOlderSetupLeftIsOfferedFirstAndSteamsDialogFollowsItsClosing()
    {
        var modal = new ModalService();
        var found = new OldSetup(["C:\\Old\\launcher.exe"], [], []);

        await modal.OfferCleanupAsync(new Cleanup(found), new Steam(true));

        Assert.Equal(typeof(OldSetupModal), modal.Type);
        Assert.Same(found, modal.Parameters![nameof(OldSetupModal.Found)]);
        var done = (TaskCompletionSource)modal.Parameters[nameof(OldSetupModal.Done)]!;
        modal.Close();
        done.SetResult(); // the dialog's disposal, after it is gone

        Await(() => modal.Type == typeof(SteamOptionModal));
    }
}
