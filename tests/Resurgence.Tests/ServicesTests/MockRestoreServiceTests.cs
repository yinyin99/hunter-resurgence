using System.IO.Compression;
using Resurgence.Services;
using Resurgence.Services.Mocks;

namespace Resurgence.Tests.ServicesTests;

/// <summary>The dev-mode restore page: an upload is judged by the entry names of the zip and what it came to stays until the service is made again.</summary>
public class MockRestoreServiceTests
{
    static MemoryStream Zip(params string[] entries)
    {
        var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var name in entries) zip.CreateEntry(name).Open().Dispose();
        bytes.Position = 0;
        return bytes;
    }

    sealed class Bytes : IProgress<long>
    {
        public List<long> Seen { get; } = [];
        public void Report(long value) => Seen.Add(value);
    }

    [Fact]
    public async Task AZipOfOurBackupToolIsKeptForTheOperatorAndTheProgressEndsAtItsLength()
    {
        var restore = new MockRestoreService { Step = TimeSpan.Zero };
        var progress = new Bytes();
        var zip = Zip("manifest.json", "profile/data.json");

        var result = await restore.UploadAsync(zip, 1000, progress);

        Assert.Equal("review", result.Status);
        Assert.Equal([200L, 400, 600, 800, 1000], progress.Seen);
        var status = (await restore.StatusAsync())!;
        Assert.Equal(("waiting for the operator", "ours"), (status.Review.Single().Note, status.Review.Single().Format));
        Assert.Null(status.RestoredUserId);
    }

    [Fact]
    public async Task AnotherToolsZipIsKeptAsOtherAndThreeZipsFillTheRoom()
    {
        var restore = new MockRestoreService { Step = TimeSpan.Zero };
        await restore.UploadAsync(Zip("index.json"), 10);
        Assert.True((await restore.StatusAsync())!.Room);
        await restore.UploadAsync(Zip("manifest.json"), 10);
        await restore.UploadAsync(Zip("index.json"), 10);

        var status = (await restore.StatusAsync())!;

        Assert.Equal(["other", "ours", "other"], status.Review.Select(z => z.Format));
        Assert.False(status.Room);
    }

    [Fact]
    public async Task AZipTheOperatorHasAlreadyDecidedOnShowsTheDecision()
    {
        var restore = new MockRestoreService { Step = TimeSpan.Zero };
        await restore.UploadAsync(Zip("mock-restored"), 10);
        await restore.UploadAsync(Zip("mock-rejected"), 10);

        var status = (await restore.StatusAsync())!;

        Assert.Equal(1001, status.RestoredUserId);
        Assert.Equal(["restored", "rejected"], status.Decisions.Select(d => d.Kind));
        Assert.Equal("Hunter01", status.Decisions[0].Handle);
        Assert.Contains("another Steam account", status.Decisions[1].Reason);
        Assert.Empty(status.Review);
    }

    [Theory]
    [InlineData("backup.zip", "inside another folder or zip")]
    [InlineData("tool.py", "holds a program")]
    [InlineData("photo.JPG", "only pictures")]
    [InlineData("notes.txt", "cannot be read as a backup")]
    public async Task AZipThatIsNoBackupIsRefusedWithTheReasonAndIsRecordedAsRefused(string entry, string reason)
    {
        var restore = new MockRestoreService { Step = TimeSpan.Zero };

        var result = await restore.UploadAsync(Zip(entry), 10);

        Assert.Equal("invalid", result.Status);
        Assert.Contains(reason, result.Message);
        var status = (await restore.StatusAsync())!;
        Assert.Empty(status.Review);
        Assert.Equal(("refused", result.Message), (status.Decisions.Single().Kind, status.Decisions.Single().Reason));
    }

    [Fact]
    public async Task AFileThatIsNotAZipIsUnavailableAndRecordsNothing()
    {
        var restore = new MockRestoreService { Step = TimeSpan.Zero };

        var result = await restore.UploadAsync(new MemoryStream("not a zip"u8.ToArray()), 9);

        Assert.Equal("unavailable", result.Status);
        var status = (await restore.StatusAsync())!;
        Assert.Empty(status.Review);
        Assert.Empty(status.Decisions);
    }

    [Fact]
    public async Task TheAccountCannotBeDeletedInTheMock() => Assert.False(await new MockRestoreService { Step = TimeSpan.Zero }.DeleteAsync());

    [Fact]
    public async Task AnOldNameIsFoundWhateverItsCaseAndSpacesAndAClaimShowsAsWaiting()
    {
        var restore = new MockRestoreService { Step = TimeSpan.Zero };
        Assert.Null((await restore.ArchiveStatusAsync())!.Claimed);

        var found = await restore.FindArchivedAsync("  OLDhunter ");
        Assert.Equal("notfound", (await restore.FindArchivedAsync("someone")).Status);
        var claim = await restore.ClaimArchivedAsync("OldHunter", true);

        Assert.Equal(("found", "OldHunter"), (found.Status, found.Profile!.Handle));
        Assert.Equal("review", claim.Status);
        var claimed = (await restore.ArchiveStatusAsync())!;
        Assert.Equal((true, "waiting", "OldHunter"), (claimed.Enabled, claimed.Claimed!.State, claimed.Claimed.Handle));
    }
}
