using Resurgence.Launcher;
using Resurgence.Services;
using static Resurgence.Tests.LauncherApp.Files;

namespace Resurgence.Tests.LauncherApp;

/// <summary>Finding the game's trophy shots in a temp Pictures folder.</summary>
public class PicturesShotsTests
{
    const string Rabbit = "2026-11-29 1852 - Test Reserve - Test Rabbit (38.0).jpg";

    [Fact]
    public void FindsTheShotsOfAnyFolderWithAScreenshotsFolderAndLeavesTheThumbnailsAndEverythingElseOut()
    {
        using var temp = new TempDir("resurgence-shots-");
        var game = Path.Combine(temp.Path, "Some Game", "Screenshots");
        Write(Path.Combine(game, Rabbit), "jpeg");
        Write(Path.Combine(game, Rabbit.Replace(".jpg", "_croppedthumbnail.jpg")), "thumb");
        Write(Path.Combine(game, "261128_161505_001.jpg"), "a camera photo");
        Write(Path.Combine(game, "2026-11-29 1900 - Test Reserve - Test Dog (1.0).jpg"), "");  // empty
        Write(Path.Combine(game, "2026-11-29 1900 - Test Reserve - Test Dog (1.0)_croppedthumbnail.jpg"), "thumb");
        Write(Path.Combine(game, "2026-11-29 1901 - Test Reserve - Test Dog (2.0).jpg"), "no thumbnail beside it: not the game's pair");
        Write(Path.Combine(game, "2026-11-30 1900 - Test Reserve - Test Dog (1.0).png"), "png");
        Write(Path.Combine(temp.Path, "Some Game", "Other", "2026-11-29 1852 - Test Reserve - Test Rabbit (38.0).jpg"), "not under Screenshots");
        Write(Path.Combine(temp.Path, "2026-11-29 1852 - Test Reserve - Test Rabbit (38.0).jpg"), "not in a game's folder");
        Write(Path.Combine(temp.Path, "Another", "Screenshots", "2026-12-01 0228 - Test Reserve - Test Dog (36.2).JPG"), "second");
        Write(Path.Combine(temp.Path, "Another", "Screenshots", "2026-12-01 0228 - Test Reserve - Test Dog (36.2)_croppedthumbnail.JPG"), "thumb");

        var found = new PicturesShots(temp.Path).Find();

        Assert.Equal([Rabbit, "2026-12-01 0228 - Test Reserve - Test Dog (36.2).JPG"], found.Select(f => f.Name).Order());
        var rabbit = found.Single(f => f.Name == Rabbit);
        Assert.Equal(4, rabbit.Length);
        using var open = rabbit.Open();
        Assert.Equal("jpeg", new StreamReader(open).ReadToEnd());
    }

    [Fact]
    public void AFileOverTheServersLimitAndAMissingPicturesFolderGiveNothing()
    {
        using var temp = new TempDir("resurgence-shots-");
        var big = Path.Combine(temp.Path, "G", "Screenshots", Rabbit);
        Directory.CreateDirectory(Path.GetDirectoryName(big)!);
        Write(big.Replace(".jpg", "_croppedthumbnail.jpg"), "thumb");
        using (var f = File.Create(big)) f.SetLength(ServerAccountApi.ShotMaxBytes + 1);
        Assert.Empty(new PicturesShots(temp.Path).Find());
        Assert.Empty(new PicturesShots(Path.Combine(temp.Path, "missing")).Find());
    }

    /// <summary>A directory junction (no privilege needed); false where the PC refuses to make one.</summary>
    static bool Junction(string link, string target)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true });
        p!.WaitForExit();
        return Directory.Exists(link);
    }

    [Fact]
    public void AJunctionInThePicturesFolderIsNotFollowedWhetherItIsTheGamesFolderOrItsScreenshotsFolder()
    {
        using var temp = new TempDir("resurgence-shots-");
        var elsewhere = Path.Combine(temp.Path, "Elsewhere", "Screenshots");
        Write(Path.Combine(elsewhere, Rabbit), "private");
        Write(Path.Combine(elsewhere, Rabbit.Replace(".jpg", "_croppedthumbnail.jpg")), "thumb");
        var pictures = Path.Combine(temp.Path, "Pictures");
        Directory.CreateDirectory(Path.Combine(pictures, "Real"));
        Directory.CreateDirectory(pictures);
        if (!Junction(Path.Combine(pictures, "Linked"), Path.GetDirectoryName(elsewhere)!)) return;
        if (!Junction(Path.Combine(pictures, "Real", "Screenshots"), elsewhere)) return;
        Assert.Empty(new PicturesShots(pictures).Find());
    }

    [Fact]
    public void AFileThatIsALinkIsNotOffered()
    {
        using var temp = new TempDir("resurgence-shots-");
        var shots = Path.Combine(temp.Path, "G", "Screenshots");
        var target = Path.Combine(temp.Path, "outside.jpg");
        Write(target, "private");
        Write(Path.Combine(shots, Rabbit.Replace(".jpg", "_croppedthumbnail.jpg")), "thumb");
        try { File.CreateSymbolicLink(Path.Combine(shots, Rabbit), target); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }  // a PC that allows no symbolic link for this user has none to refuse
        Assert.Empty(new PicturesShots(temp.Path).Find());
    }

    [Fact]
    public void AFileOrFolderWithAReparsePointOrCloudAttributeThatIsNoLinkIsStillOffered()
    {
        using var temp = new TempDir("resurgence-shots-");
        var shots = Path.Combine(temp.Path, "G", "Screenshots");
        Write(Path.Combine(shots, Rabbit), "jpeg");
        Write(Path.Combine(shots, Rabbit.Replace(".jpg", "_croppedthumbnail.jpg")), "thumb");
        // a OneDrive placeholder is a reparse point with an offline file: no link target, and the attributes a plain test file can be given are the nearest to it
        File.SetAttributes(Path.Combine(shots, Rabbit), FileAttributes.Offline);
        Assert.Equal([Rabbit], new PicturesShots(temp.Path).Find().Select(f => f.Name));
    }
}
