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

    static OldSetup Found() => new(["C:\\Old\\launcher.exe"], ["C:\\Old\\unpacked"], ["C:\\Game\\stray.log"]);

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
        var found = Found();
        var cut = Render<OldSetupModal>(p => p.Add(d => d.Found, found).Add(d => d.Done, new TaskCompletionSource()));

        Assert.Equal(T("Cleanup.Title"), cut.Find("h1").TextContent);
        Assert.Equal(["C:\\Old\\launcher.exe", "C:\\Old\\unpacked", "C:\\Game\\stray.log"], cut.FindAll("li").Select(li => li.TextContent));

        cut.Find("#old-delete").Click();

        Assert.Same(found, clean.Cleaned);
        Assert.Null(Modal.Type);
    }

    [Fact]
    public void ARefusedCleanUpShowsTheMessageAndKeepsTheDialogOpen()
    {
        Clean().Answer = Result.Fail("Access to the path is denied.");
        Modal.Show<OldSetupModal>();
        var cut = Render<OldSetupModal>(p => p.Add(d => d.Found, Found()).Add(d => d.Done, new TaskCompletionSource()));

        cut.Find("#old-delete").Click();

        Assert.Equal("Access to the path is denied.", cut.Find("p.error").TextContent);
        Assert.NotNull(Modal.Type);
        Assert.False(cut.Find("#old-delete").HasAttribute("disabled"));
    }

    [Fact]
    public async Task NotNowClosesAndTheDoneTaskCompletesOnlyOnceTheDialogIsGone()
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
}
