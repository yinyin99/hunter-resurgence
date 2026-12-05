using System.IO;
using System.Text.RegularExpressions;
using Resurgence.Services;

namespace Resurgence.Launcher;

/// <summary>The trophy shots the game saved on this PC: in a folder of the Windows Pictures folder, under <c>Screenshots</c>, one picture named <c>YYYY-MM-DD HHMM - reserve - animal (score).jpg</c> for each
/// (and a <c>_croppedthumbnail</c> copy, which is left out; the game writes both, so a picture without its thumbnail beside it is not offered). The game's folder is any folder there that has a <c>Screenshots</c> folder, so the launcher needs no name of it. Read-only: a file is only opened to be sent.</summary>
public sealed partial class PicturesShots(string? pictures = null) : ILocalShots
{
    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{4} - .+ - .+ \(.*\)\.jpe?g\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Named();

    /// <summary>A real folder or file: a junction or a symbolic link is not followed, so a link a program put in the Pictures folder cannot make the launcher read, or send, a file from elsewhere. Other reparse points stay: a OneDrive
    /// or other cloud placeholder is one (a Pictures folder kept in the cloud), and has no link target.</summary>
    static bool Plain(FileSystemInfo info) => info.Exists && info.LinkTarget is null;

    public IReadOnlyList<LocalShotFile> Find()
    {
        var root = pictures ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var found = new List<LocalShotFile>();
        foreach (var folder in Directory.Exists(root) ? Directory.EnumerateDirectories(root) : [])
            try
            {
                if (!Plain(new DirectoryInfo(folder)) || new DirectoryInfo(Path.Combine(folder, "Screenshots")) is not { } shots || !Plain(shots)) continue;
                foreach (var path in Directory.EnumerateFiles(shots.FullName, "*.jp*g"))
                {
                    var thumbnail = Path.Combine(shots.FullName, Path.GetFileNameWithoutExtension(path) + "_croppedthumbnail" + Path.GetExtension(path));
                    if (Named().IsMatch(Path.GetFileName(path)) && new FileInfo(path) is { Length: > 0 and <= ServerAccountApi.ShotMaxBytes } info && Plain(info) && Plain(new FileInfo(thumbnail)))
                        found.Add(new(info.Name, info.Length, () => File.OpenRead(path)));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a folder that cannot be read has no shots to offer: the others are still looked at
            }
        return found;
    }
}
