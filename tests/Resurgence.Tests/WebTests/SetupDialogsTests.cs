using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

public sealed class SetupDialogsTests : UiPageContext
{
    sealed class Cleanup : ICleanupService
    {
        public Result Answer = Result.Success;
        public OldSetup? Cleaned;
        public Task<OldSetup?> FindAsync() => Task.FromResult<OldSetup?>(null);
        public Task<Result> CleanAsync(OldSetup found) { Cleaned = found; return Task.FromResult(Answer); }
    }

    sealed class Kit : IKitService
    {
        public Result Answer = Result.Success;
        public int SetUps;
        public bool Available => true;
        public string? Problem => null;
        public Task<KitPlan?> StartAsync() => Task.FromResult<KitPlan?>(null);
        public KitPlan Plan() => throw new NotSupportedException();
        public Task<Result> SetUpAsync() { SetUps++; return Task.FromResult(Answer); }
        public Task<bool> DirectAsync() => Task.FromResult(false);
        public Task<Result> RemoveAsync() => Task.FromResult(Result.Success);
    }

    static OldSetup Found(bool? kit = null) => new(["C:\\Old\\launcher.exe"], ["C:\\Old\\unpacked"], ["C:\\Game\\stray.log"], kit);

    Cleanup Clean()
    {
        var c = new Cleanup();
        Services.AddSingleton<ICleanupService>(c);
        return c;
    }

    [Fact]
    public void TheOlderSetupDialogListsWhatWasFoundAndDeletingItClosesTheDialog()
    {
        var clean = Clean();
        Modal.Show<OldSetupModal>();
        var found = Found(true);
        var cut = Render<OldSetupModal>(p => p.Add(d => d.Found, found).Add(d => d.Done, new TaskCompletionSource()));

        Assert.Equal(T("Cleanup.Title"), cut.Find("h1").TextContent);
        Assert.Equal(["C:\\Old\\launcher.exe", "C:\\Old\\unpacked", "C:\\Game\\stray.log"], cut.FindAll("li").Select(li => li.TextContent));
        Assert.Contains(T("Cleanup.KitKept"), cut.Markup);

        cut.Find("#old-delete").Click();

        Assert.Same(found, clean.Cleaned);
        Assert.Null(Modal.Type);
    }

    [Fact]
    public void ARefusedCleanUpShowsTheMessageAndKeepsTheDialogOpen()
    {
        Clean().Answer = Result.Fail("Access to the path is denied.");
        Modal.Show<OldSetupModal>();
        var cut = Render<OldSetupModal>(p => p.Add(d => d.Found, Found(false)).Add(d => d.Done, new TaskCompletionSource()));
        Assert.Contains(T("Cleanup.KitReplace"), cut.Markup);

        cut.Find("#old-delete").Click();

        Assert.Equal("Access to the path is denied.", cut.Find("p.error").TextContent);
        Assert.NotNull(Modal.Type);
        Assert.False(cut.Find("#old-delete").HasAttribute("disabled"));
    }

    [Fact]
    public async Task NotNowClosesAndTheKitDialogIsToldTheOlderSetupIsGone()
    {
        Clean();
        var done = new TaskCompletionSource();
        Modal.Show<OldSetupModal>();
        var cut = Render<OldSetupModal>(p => p.Add(d => d.Found, Found()).Add(d => d.Done, done));

        cut.Find("button.btn-inverse").Click();
        Assert.Null(Modal.Type);
        Assert.False(done.Task.IsCompleted);
        await DisposeComponentsAsync();
        Assert.True(done.Task.IsCompleted);
    }

    [Fact]
    public void WhenOnlyAKitIsLeftThereIsNothingToDeleteJustOk()
    {
        Clean();
        Modal.Show<OldSetupModal>();
        var cut = Render<OldSetupModal>(p => p.Add(d => d.Found, new OldSetup([], [], [], true)).Add(d => d.Done, new TaskCompletionSource()));
        Assert.Empty(cut.FindAll("#old-delete, ul"));
        cut.Find("#old-ok").Click();
        Assert.Null(Modal.Type);
    }

    static KitPlan Plan(string? notice = null) => new(["host-a.test", "host-b.test"], "Test CA", "C:\\Kit", "C:\\Windows\\hosts", notice);

    [Fact]
    public void TheKitDialogShowsThePlanAndSettingUpClosesItWithADoneNotice()
    {
        var kit = new Kit();
        Services.AddSingleton<IKitService>(kit);
        Modal.Show<KitSetupModal>();
        var cut = Render<KitSetupModal>(p => p.Add(d => d.Plan, Plan("Setup is needed now.")));

        Assert.Equal("Setup is needed now.", cut.Find("p.notice").TextContent);
        Assert.Equal(T("Kit.Plan", 2, "Test CA", "C:\\Kit", "C:\\Windows\\hosts"), cut.Find("p.plan").TextContent);
        Assert.Equal(["host-a.test", "host-b.test"], cut.FindAll("li").Select(li => li.TextContent));

        cut.Find("#kit-setup").Click();

        Assert.Equal(1, kit.SetUps);
        Assert.Equal(T("Kit.Done"), AlertText); // the dialog closed and the notice took its place
    }

    [Fact]
    public async Task AFailedSetupShowsItsMessageAndNotNowClosesTellingTheDoneTask()
    {
        Services.AddSingleton<IKitService>(new Kit { Answer = Result.Fail("The prompt was refused.") });
        Modal.Show<KitSetupModal>();
        var done = new TaskCompletionSource();
        var cut = Render<KitSetupModal>(p => p.Add(d => d.Plan, Plan()).Add(d => d.Done, done));
        Assert.Empty(cut.FindAll("p.notice"));

        cut.Find("#kit-setup").Click();
        Assert.Equal("The prompt was refused.", cut.Find("p.error").TextContent);
        Assert.NotNull(Modal.Type);

        cut.Find("button.btn-inverse").Click();
        Assert.Null(Modal.Type);
        await DisposeComponentsAsync();
        Assert.True(done.Task.IsCompleted);
    }
}
