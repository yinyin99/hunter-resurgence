using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Ui.Pages;

namespace Resurgence.Tests.WebTests;

public sealed class RestoreFlowTests : UiPageContext
{
    sealed class Server : IRestoreService
    {
        public RestoreStatus Status = new(null, [], []);
        public ArchiveStatus Archive = new(true, null);
        public ArchiveFind Found = new("notfound");
        public RestoreResult Claim = new("restored", "");
        public Task<RestoreResult>? Upload;
        public long ProgressAt = -1;
        public readonly List<string> Calls = [];

        public Task<RestoreStatus?> StatusAsync() => Task.FromResult<RestoreStatus?>(Status);
        public Task<RestoreResult> UploadAsync(Stream zip, long length, IProgress<long>? progress = null)
        {
            Calls.Add($"upload {length}");
            if (ProgressAt >= 0) progress?.Report(ProgressAt);
            return Upload ?? Task.FromResult(new RestoreResult("review", ""));
        }
        public Task<RestoreResult> UploadShotAsync(string name, Stream picture, long length) => Task.FromResult(new RestoreResult("review", ""));
        public Task<bool> DeleteAsync() => Task.FromResult(false);
        public Task<ArchiveStatus?> ArchiveStatusAsync() => Task.FromResult<ArchiveStatus?>(Archive);
        public Task<ArchiveFind> FindArchivedAsync(string name) { Calls.Add("find " + name); return Task.FromResult(Found); }
        public Task<RestoreResult> ClaimArchivedAsync(string oldName, bool useOldName) { Calls.Add($"claim {oldName} {useOldName}"); return Task.FromResult(Claim); }
    }

    readonly Server server = new();

    public RestoreFlowTests() => Services.AddSingleton<IRestoreService>(server);

    static ArchivedProfile Profile(bool nameFree = true) => new("OldHunter", 4200, 31, 12, 3, true, false, true, nameFree);

    static IReadOnlyList<string> Steps(IRenderedComponent<RestoreBackup> cut) => cut.FindAll("ol.steps li").Select(li => li.ClassName ?? "").ToList();

    [Fact]
    public void TheClaimShowsWhatWasFoundAndRestoringItLandsOnTheLastStep()
    {
        server.Found = new("found", Profile());
        var cut = Render<RestoreBackup>();
        Assert.Equal(["cur", "", ""], Steps(cut));

        cut.FindAll("button.choice")[1].Click();
        Assert.Equal(["done", "cur", ""], Steps(cut));
        Assert.True(cut.Find("button.btn-primary").HasAttribute("disabled")); // no name typed

        cut.Find("#oldname").Input(" OldHunter ");
        cut.Find("button.btn-primary").Click();

        Assert.Contains("find OldHunter", server.Calls);
        var profile = cut.Find("div.prof");
        Assert.Contains("OldHunter", profile.TextContent);
        Assert.Contains(T("Claim.Score", 4200L), profile.TextContent);
        Assert.Contains(T("Claim.Counts", 31, 12, 3), profile.TextContent);
        Assert.Contains(T("Claim.Flags", T("Claim.Yes"), T("Claim.No"), T("Claim.Yes")), profile.TextContent);
        Assert.False(cut.Find("label.use input").HasAttribute("disabled"));

        cut.Find("label.use input").Change(true);
        cut.Find("button.btn-danger").Click();

        Assert.Contains("claim OldHunter True", server.Calls);
        Assert.Equal(["done", "done", "cur"], Steps(cut));
        Assert.Empty(cut.FindAll("div.prof"));
    }

    [Fact]
    public void ANameThatIsNotFreeCannotBeKeptAndANameThatWasNotFoundSaysSo()
    {
        server.Found = new("found", Profile(nameFree: false));
        var cut = Render<RestoreBackup>();
        cut.FindAll("button.choice")[1].Click();
        cut.Find("#oldname").Input("OldHunter");
        cut.Find("button.btn-primary").Click();
        Assert.True(cut.Find("label.use input").HasAttribute("disabled"));

        server.Found = new("notfound");
        cut.Find("button.btn-primary").Click();
        Assert.Equal(T("Claim.Find.notfound"), cut.Find("p.note").TextContent);
        Assert.DoesNotContain("bad", cut.Find("p.note").ClassList);
        Assert.Empty(cut.FindAll("div.prof"));

        server.Found = new("limit");
        cut.Find("button.btn-primary").Click();
        Assert.Contains("bad", cut.Find("p.note").ClassList);
    }

    [Fact]
    public void ARefusedClaimShowsTheServersMessageAndStaysOnTheClaim()
    {
        server.Found = new("found", Profile());
        server.Claim = new("refused", "That profile is not yours to claim.");
        var cut = Render<RestoreBackup>();
        cut.FindAll("button.choice")[1].Click();
        cut.Find("#oldname").Input("OldHunter");
        cut.Find("button.btn-primary").Click();

        cut.Find("button.btn-danger").Click();

        Assert.Equal("That profile is not yours to claim.", cut.Find("p.note.bad").TextContent);
        Assert.Equal(["done", "cur", ""], Steps(cut));
    }

    [Fact]
    public void TheClaimOptionIsOnlyThereWhileTheServerKeepsOldProfilesAndNoneIsClaimed()
    {
        server.Archive = new(false, null);
        Assert.Single(Render<RestoreBackup>().FindAll("button.choice"));
    }

    [Fact]
    public void TheStepButtonsAndBackGoBackToTheChoice()
    {
        var cut = Render<RestoreBackup>();
        cut.FindAll("button.choice")[0].Click();
        Assert.Equal(["done", "cur", ""], Steps(cut));
        Assert.Equal(3, cut.FindAll("ul.rules li").Count);

        cut.Find("p.actions button").Click();
        Assert.Equal(["cur", "", ""], Steps(cut));

        cut.FindAll("button.choice")[0].Click();
        cut.FindAll("ol.steps li button")[0].Click();
        Assert.Equal(["cur", "", ""], Steps(cut));
    }

    [Fact]
    public void AZipIsUploadedWithItsProgressAndTheResultIsTheNextStep()
    {
        var gate = new TaskCompletionSource<RestoreResult>();
        server.Upload = gate.Task;
        server.ProgressAt = 5;
        var cut = Render<RestoreBackup>();
        cut.FindAll("button.choice")[0].Click();
        Assert.True(cut.Find("div.row button.btn-primary").HasAttribute("disabled")); // no file chosen yet

        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("0123456789", "backup.zip"));
        Assert.False(cut.Find("div.row button.btn-primary").HasAttribute("disabled"));
        cut.Find("div.row button.btn-primary").Click();

        Assert.Contains("upload 10", server.Calls);
        Assert.Equal(T("Restore.Working"), cut.Find("div.row button.btn-primary").TextContent);
        // the progress is reported from the upload's thread
        cut.WaitForAssertion(() => Assert.Equal("50", cut.Find("div.bar").GetAttribute("aria-valuenow")));
        cut.WaitForAssertion(() => Assert.Contains("50 %", cut.Find("p.sub").TextContent));
        Assert.Contains("backup.zip", cut.Find("p.sub").TextContent);

        server.Status = new(null, [new(1_700_000_000, "", "ours")], []);
        gate.SetResult(new("review", ""));

        cut.WaitForAssertion(() => Assert.Equal(["done", "done", "cur"], Steps(cut)));
        Assert.Equal("wait", cut.Find("div.now").GetAttribute("data-tone"));
        Assert.Equal(T("Restore.Result.review"), cut.Find("b.t").TextContent);
    }

    [Theory]
    [InlineData("restored", "ok")]
    [InlineData("already", "ok")]
    [InlineData("quota", "warn")]
    [InlineData("paused", "warn")]
    [InlineData("too_large", "bad")]
    [InlineData("invalid", "bad")]
    [InlineData("signed_out", "bad")]
    [InlineData("error", "bad")]
    public void EachUploadResultHasItsToneAndTheServersWordsUnderIt(string status, string tone)
    {
        server.Upload = Task.FromResult(new RestoreResult(status, "The server says so.", "report line"));
        var cut = Render<RestoreBackup>();
        cut.FindAll("button.choice")[0].Click();
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("zip", "backup.zip"));
        cut.Find("div.row button.btn-primary").Click();

        cut.WaitForAssertion(() => Assert.Equal(tone, cut.Find("div.now").GetAttribute("data-tone")));
        Assert.Equal(T("Restore.Result." + status), cut.Find("b.t").TextContent);
        if (tone is "warn" or "bad") Assert.Contains("The server says so.", cut.Find("div.now").TextContent);
        Assert.Equal("report line", cut.Find("details.more pre").TextContent);
    }

    [Fact]
    public void AnUnreadableUploadIsWrittenWithTheDateOfTheRefusalTheServerRecorded()
    {
        server.Upload = Task.FromResult(new RestoreResult("invalid", "No game files in it."));
        var cut = Render<RestoreBackup>();
        cut.FindAll("button.choice")[0].Click();
        server.Status = new(null, [], [new(1_700_000_000, "refused", null, null, false, "No game files in it.")]); // read again after the upload
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("zip", "backup.zip"));
        cut.Find("div.row button.btn-primary").Click();

        cut.WaitForAssertion(() => Assert.Contains("2023", cut.Find("b.t").TextContent));
        Assert.Equal(T("Restore.Next.redo"), cut.Find("p.next").TextContent.Replace(T("Restore.NextLabel"), "").Trim());
    }
}
