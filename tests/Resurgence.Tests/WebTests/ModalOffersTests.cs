using Resurgence.Services;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

public class ModalOffersTests
{
    sealed class Kit(bool available, KitPlan? plan, string? problem = null) : IKitService
    {
        public bool Available => available;
        public string? Problem => problem;
        public Task<KitPlan?> StartAsync() => Task.FromResult(plan);
        public KitPlan Plan() => throw new NotSupportedException();
        public Task<Result> SetUpAsync() => Task.FromResult(Result.Success);
        public Task<bool> DirectAsync() => Task.FromResult(false);
        public Task<Result> RemoveAsync() => Task.FromResult(Result.Success);
    }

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

    static readonly KitPlan Plan = new(["host.test"], "Test CA", "C:\\Kit", "C:\\hosts", null);

    static void Await(Func<bool> condition) => Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)));

    [Fact]
    public async Task TheKitDialogComesFirstAndSteamsFollowsOnlyAfterItIsClosed()
    {
        var modal = new ModalService();

        await modal.OfferKitAsync(new Kit(true, Plan), new Steam(true));

        Assert.Equal(typeof(KitSetupModal), modal.Type);
        Assert.Same(Plan, modal.Parameters![nameof(KitSetupModal.Plan)]);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(typeof(KitSetupModal), modal.Type); // Steam waits
        var done = (TaskCompletionSource)modal.Parameters[nameof(KitSetupModal.Done)]!;
        modal.Close();
        done.SetResult(); // the dialog's disposal, after it is gone

        Await(() => modal.Type == typeof(SteamOptionModal));
    }

    [Fact]
    public async Task AKitProblemIsShownInAnAlertAndSteamWaitsForTheNextStart()
    {
        var modal = new ModalService();

        await modal.OfferKitAsync(new Kit(true, null, "Port 443 is busy."), new Steam(true));

        Assert.Equal(typeof(AlertDialog), modal.Type);
        Assert.Equal("Port 443 is busy.", modal.Parameters!["Text"]);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, typeof(SteamOptionModal))]
    public async Task WithoutAKitSetupSteamsDialogOpensWhenItIsDue(bool due, Type? shown)
    {
        var modal = new ModalService();
        await modal.OfferKitAsync(new Kit(false, null), new Steam(due));
        Assert.Equal(shown, modal.Type);

        var again = new ModalService();
        await again.OfferKitAsync(new Kit(true, null), new Steam(due)); // a kit with nothing to set up and no problem
        Assert.Equal(shown, again.Type);
    }

    [Fact]
    public async Task SteamsDialogNeverReplacesAnotherDialog()
    {
        var modal = new ModalService();
        modal.Alert("something else");
        await modal.OfferKitAsync(new Kit(false, null), new Steam(true));
        Assert.Equal(typeof(AlertDialog), modal.Type);
    }

    [Fact]
    public async Task WhatAnOlderSetupLeftIsOfferedFirstAndTheKitFollowsItsClosing()
    {
        var modal = new ModalService();
        var found = new OldSetup(["C:\\Old\\launcher.exe"], [], [], null);

        await modal.OfferCleanupAsync(new Cleanup(found), new Kit(true, Plan), new Steam(false));

        Assert.Equal(typeof(OldSetupModal), modal.Type);
        Assert.Same(found, modal.Parameters![nameof(OldSetupModal.Found)]);
        var done = (TaskCompletionSource)modal.Parameters[nameof(OldSetupModal.Done)]!;
        modal.Close();
        done.SetResult(); // the dialog's disposal, after it is gone

        Await(() => modal.Type == typeof(KitSetupModal));
    }

    [Fact]
    public async Task WithNothingLeftTheCleanUpSkipsToTheKit()
    {
        var modal = new ModalService();
        await modal.OfferCleanupAsync(new Cleanup(null), new Kit(true, Plan), new Steam(false));
        Assert.Equal(typeof(KitSetupModal), modal.Type);
    }
}
