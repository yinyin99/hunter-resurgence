using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Resurgence.Launcher;

/// <summary>
/// #1466: the files Windows opens to start the game, and the first one it refuses. Before any of the game's code runs, Windows' loader opens each DLL the exe imports (and theirs) to read and run it, in its search order, and
/// takes the first copy it finds; a copy the game's user may not open ends the game at once with access denied (exit code 3221225506), even when a good copy lies further on. This walks the same files the same way, as the launcher's
/// user (the game's). Not followed: delay-loaded imports (they load later) and the side-by-side runtimes a manifest names (ponytail: the loader finds those in WinSxS, which Windows keeps itself).
/// </summary>
public static class StartFiles
{
    /// <summary>
    /// The first file of <paramref name="exe"/>'s start that Windows refuses to open to read and run, null when every one found opens. <paramref name="after"/>: the folders searched after the exe's own, in order
    /// (default <see cref="Searched"/>); <paramref name="mapped"/>: the DLL names Windows maps without looking for a file (default the known DLLs; the API sets <c>api-ms-</c> and <c>ext-ms-</c> are always left out).
    /// </summary>
    public static string? Refused(string exe, IEnumerable<string>? after = null, IReadOnlySet<string>? mapped = null)
    {
        var folders = after?.Prepend(Path.GetDirectoryName(exe)!).ToArray() ?? [Path.GetDirectoryName(exe)!, .. Searched(Environment.GetEnvironmentVariable("PATH"))];
        mapped ??= KnownDlls();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var todo = new Queue<string>(Imports(exe));
        while (todo.TryDequeue(out var name))
        {
            if (!seen.Add(name) || mapped.Contains(name) || name.StartsWith("api-ms-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var path in folders.Select(f => Path.Combine(f, name)))
            {
                var error = Open(path);
                if (error is FileNotFound or PathNotFound) continue;
                if (error == AccessDenied) return path;
                if (error == 0) foreach (var n in Imports(path)) todo.Enqueue(n);
                break;
            }
        }
        return null;
    }

    /// <summary>
    /// Where a 32-bit game's loader looks after the exe's folder: the 32-bit system folder, the 16-bit one, Windows, then the folders of the <paramref name="path"/> the game inherits, as the game sees them (Windows shows a
    /// 32-bit process the 32-bit system folder in place of <c>System32</c> and its subfolders).
    /// </summary>
    internal static IEnumerable<string> Searched(string? path)
    {
        var (system, x86) = (Environment.SystemDirectory.TrimEnd('\\'), Environment.GetFolderPath(Environment.SpecialFolder.SystemX86));
        return
        [
            x86,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System"),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            .. (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(f => f.TrimEnd('\\') is var d && (d.Equals(system, StringComparison.OrdinalIgnoreCase) || d.StartsWith(system + '\\', StringComparison.OrdinalIgnoreCase)) ? x86 + d[system.Length..] : f),
        ];
    }

    static IReadOnlySet<string> KnownDlls()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\KnownDLLs");
        return (key?.GetValueNames() ?? []).Select(v => key!.GetValue(v) as string).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The names of the DLLs a PE file imports; none when it cannot be read or is not a PE file.</summary>
    static List<string> Imports(string path)
    {
        var names = new List<string>();
        try
        {
            using var pe = new PEReader(File.OpenRead(path));
            if (pe.PEHeaders.PEHeader?.ImportTableDirectory is not { RelativeVirtualAddress: > 0 and var table }) return names;
            // each import descriptor is five 32-bit fields, the fourth the address of the DLL's name; a zero name ends the table, and so does one no file can have (2 GB or more: the reader refuses it)
            for (var r = pe.GetSectionData(table).GetReader(); r.RemainingBytes >= 20; r.Offset += 4)
            {
                r.Offset += 12;
                var name = r.ReadInt32();
                if (name <= 0) break;
                var s = pe.GetSectionData(name).GetReader();
                if (s.IndexOf(0) is var length and > 0) names.Add(s.ReadUTF8(length));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException) { }
        return names;
    }

    /// <summary>Opens the file as Windows' loader does (read its data, run it); the Windows error, 0 when it opens.</summary>
    static int Open(string path)
    {
        using var file = CreateFileW(path, Synchronize | FileReadData | FileExecute, 7, 0, 3, 0, 0);
        return file.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
    }

    const int FileNotFound = 2, PathNotFound = 3, AccessDenied = 5;
    const uint FileReadData = 1, FileExecute = 32, Synchronize = 1 << 20;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
}
