using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Resurgence.Launcher;

/// <summary>How the launcher keeps a file that others may hold open (launcher.json, runs.json, Steam's localconfig.vdf): the new file replaces the old one whole (<see cref="Replace"/>) and every reader opens it sharing write and delete (<see cref="OpenRead"/>),
/// so an antivirus scan, the search indexer or a second launcher reading it does not make the save fail. A save that fails anyway is logged once per file and cause (<see cref="Failed"/>).</summary>
static class FileSwap
{
    static readonly ConcurrentDictionary<string, string> Failing = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The file opened for reading, sharing write and delete: a reader that held it unshared made the replace fail (#1147, #1149).</summary>
    public static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    public static byte[] ReadAll(string path)
    {
        using var f = OpenRead(path);
        using var m = new MemoryStream();
        f.CopyTo(m);
        return m.ToArray();
    }

    /// <summary>Writes <paramref name="bytes"/> next to the file and puts them in its place (a crash never leaves a half file; a reader that has the old one open keeps it). Throws IOException or UnauthorizedAccessException when it cannot.</summary>
    public static void Replace(string path, byte[] bytes)
    {
        var tmp = path + ".part";
        File.WriteAllBytes(tmp, bytes);
        if (File.Exists(path)) File.Replace(tmp, path, null, true); else File.Move(tmp, path);
        Failing.TryRemove(path, out _);
    }

    /// <summary>Logs that <paramref name="path"/> was not saved, once per file and cause until a save of it succeeds.</summary>
    public static void Failed(ILogger? log, string path, Exception e)
    {
        var cause = $"{e.GetType().Name} {e.HResult}";
        if (Failing.TryGetValue(path, out var seen) && seen == cause) return;
        Failing[path] = cause;
        log?.LogWarning("{File} was not saved: {Message}", Path.GetFileName(path), e.Message);
    }
}
