using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Resurgence.Services;
using Resurgence.Ui;
using Resurgence.Ui.Components;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

/// <summary>The banner of an announced downtime, and the question before a hunt starts in its last minutes (docs/server.md#planned-downtime).</summary>
public sealed class MaintenanceBannerTests : UiContext
{
    sealed class Plan(PlannedMaintenance? first) : IMaintenanceService
    {
        public PlannedMaintenance? Value { get; set; } = first;
        public Task<PlannedMaintenance?> GetAsync() => Task.FromResult(Value);
    }

    Plan Serve(PlannedMaintenance? plan)
    {
        var fake = new Plan(plan);
        Services.AddSingleton<IMaintenanceService>(fake);
        return fake;
    }

    [Fact]
    public void TheBannerShowsTheTimeTheLengthAndTheNoteWhileADowntimeIsAnnounced()
    {
        Serve(new(new DateTimeOffset(2041, 3, 10, 11, 5, 0, TimeSpan.Zero), 20, "New release"));
        var banner = Render<MaintenanceBanner>().Find("#maintenance-banner");
        Assert.Equal(["Server maintenance planned: 03-10 11:05 UTC. Finish your hunt before then.", "Expected length: about 20 min.", "New release"], banner.Children.Select(c => c.TextContent));
    }

    [Fact]
    public void TheTimeIsOnTheClockOfThePagesZoneAndNamesItsOffset()
    {
        Serve(new(new DateTimeOffset(2041, 3, 10, 11, 5, 0, TimeSpan.Zero), null, null));
        string Text(TimeZoneInfo zone) => Render<MaintenanceBanner>(p => p.AddCascadingValue("Zone", zone)).Find("#maintenance-banner .text").TextContent;
        Assert.Equal("Server maintenance planned: 03-10 12:05 UTC+1. Finish your hunt before then.", Text(TimeZoneInfo.CreateCustomTimeZone("one", TimeSpan.FromHours(1), "one", "one")));
        Assert.Equal("Server maintenance planned: 03-10 06:35 UTC-4:30. Finish your hunt before then.", Text(TimeZoneInfo.CreateCustomTimeZone("odd", TimeSpan.FromMinutes(-270), "odd", "odd")));
    }

    [Fact]
    public void TheBannerHasOnlyTheTimeWhenThereIsNoLengthAndNoNote()
    {
        Serve(new(DateTimeOffset.UtcNow.AddHours(1), null, null));
        var banner = Render<MaintenanceBanner>().Find("#maintenance-banner");
        Assert.Single(banner.Children);
    }

    [Fact]
    public void NothingShowsWhenNoneIsAnnounced() =>
        Assert.Empty(Render<MaintenanceBanner>().FindAll("#maintenance-banner"));  // the mock announces none

    [Fact]
    public void NothingShowsOnceTheTimeHasPassed()
    {
        Serve(new(DateTimeOffset.UtcNow.AddMinutes(-1), 20, null));
        Assert.Empty(Render<MaintenanceBanner>().FindAll("#maintenance-banner"));
    }

    [Fact]
    public async Task AHuntStartedInTheLastFiveMinutesAsksFirstAndTheAnswerDecidesAndOtherwiseItGoesOn()
    {
        var l = Services.GetRequiredService<IStringLocalizer<Strings>>();
        var modal = new ModalService();

        Assert.True(await modal.MaintenanceFirst(new Plan(null), l));
        Assert.True(await modal.MaintenanceFirst(new Plan(new(DateTimeOffset.UtcNow.AddMinutes(30), null, null)), l));  // not near yet
        Assert.Null(modal.Type);

        var soon = new Plan(new(DateTimeOffset.UtcNow.AddMinutes(3).AddSeconds(30), null, null));
        var no = modal.MaintenanceFirst(soon, l);
        Assert.Equal(typeof(AlertDialog), modal.Type);  // the answer of the server is at hand: the dialog is up before the call returns
        var text = (string)modal.Parameters!["Text"]!;
        Assert.Equal("Server maintenance in 4 min: your hunt will be cut. Start anyway?", text);  // rounded up
        Assert.Equal(("Start anyway", "Wait"), ((string)modal.Parameters[nameof(AlertDialog.YesLabel)]!, (string)modal.Parameters[nameof(AlertDialog.NoLabel)]!));
        ((TaskCompletionSource<bool>)modal.Parameters["Answer"]!).SetResult(false);
        Assert.False(await no);  // Wait: the hunt does not start

        var yes = modal.MaintenanceFirst(soon, l);
        ((TaskCompletionSource<bool>)modal.Parameters!["Answer"]!).SetResult(true);
        Assert.True(await yes);  // Start anyway
    }

    // #1707: the system drive is low: the install check's warning, Start anyway starts, Cancel does not; with room there is no question
    [Fact]
    public async Task ALowSystemDriveAsksBeforeAStartAndCancelStopsIt()
    {
        var l = Services.GetRequiredService<IStringLocalizer<Strings>>();
        var modal = new ModalService();
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger<Resurgence.Services.Mocks.MockLauncherBridge>.Instance;

        Assert.True(await modal.LowDiskFirst(new Resurgence.Services.Mocks.MockLauncherBridge(log), l));
        Assert.Null(modal.Type);

        var bridge = new Resurgence.Services.Mocks.MockLauncherBridge(log, "check:systemdisk");
        var no = modal.LowDiskFirst(bridge, l);
        await Task.Run(() => SpinWait.SpinUntil(() => modal.Type is not null, TimeSpan.FromSeconds(5)));
        Assert.Equal(typeof(AlertDialog), modal.Type);
        Assert.Contains(@"228 MB is left on C:\", (string)modal.Parameters!["Text"]!);
        Assert.Contains("likely to crash at start", (string)modal.Parameters["Text"]!);
        Assert.Equal(("Start anyway", "Cancel"), ((string)modal.Parameters[nameof(AlertDialog.YesLabel)]!, (string)modal.Parameters[nameof(AlertDialog.NoLabel)]!));
        ((TaskCompletionSource<bool>)modal.Parameters["Answer"]!).SetResult(false);
        Assert.False(await no);
        modal.Close();

        var yes = modal.LowDiskFirst(bridge, l);
        await Task.Run(() => SpinWait.SpinUntil(() => modal.Type is not null, TimeSpan.FromSeconds(5)));
        ((TaskCompletionSource<bool>)modal.Parameters!["Answer"]!).SetResult(true);
        Assert.True(await yes);
    }
}
