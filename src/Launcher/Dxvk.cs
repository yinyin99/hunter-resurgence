using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace Resurgence.Launcher;

/// <summary>What <see cref="Dxvk.Prepare"/> decided for one start: <paramref name="On"/> the game runs on DXVK, <paramref name="Text"/> the state and why, for launcher.log, runs.json and the problem report.</summary>
public sealed record DxvkPlan(bool On, string Text);

/// <summary>
/// The Vulkan renderer (docs/launcher.md#vulkan-renderer-dxvk, #1637): DXVK's 32-bit <c>d3d9.dll</c> next to the game's exe replaces the game's Direct3D 9, which keeps a system-memory copy of every texture inside the 4 GB of the 32-bit game.
/// On by default (<see cref="Prefs.Dxvk"/>), when the PC can run it: before each start the PC is asked for a Vulkan 1.3 device (<see cref="Vulkan.ProbeOnce"/>), the DLL shipped with the launcher is the pinned one (<see cref="Sha256"/>, the official
/// release's) and the game folder has no other <c>d3d9.dll</c> or <c>dxvk.conf</c>. Then the two files are put there; in any other case they are taken away again, and the game starts on its own Direct3D 9.
/// A game that closes while it starts with DXVK on turns it off for this PC (<see cref="Fallback"/>); the player turns it on again in the Game settings.
/// </summary>
/// <param name="prefs">The player's choices: <see cref="Prefs.Dxvk"/> and what the fallback wrote.</param>
/// <param name="save">Writes <paramref name="prefs"/>.</param>
/// <param name="source">The folder of the launcher that holds the DLL to copy (<c>dxvk</c> next to the launcher's exe).</param>
/// <param name="data">The launcher's data folder: DXVK's own log and shader cache are written to its <c>dxvk</c> folder, not into the game folder.</param>
/// <param name="vulkan">The PC's Vulkan check; default <see cref="Vulkan.ProbeOnce"/>, given at most <see cref="ProbeWithin"/>.</param>
/// <param name="pin">The DLL that counts as DXVK's; default <see cref="Official"/> (a test has no file with that hash).</param>
/// <param name="within">How long the Vulkan check may take; default <see cref="ProbeWithin"/>.</param>
public sealed class Dxvk(Prefs prefs, Action save, string source, string data, Func<VulkanCheck>? vulkan = null, ILogger? log = null, DxvkPin? pin = null, TimeSpan? within = null)
{
    public const string Version = "3.2.1";
    public const string Dll = "d3d9.dll";
    public const string Conf = "dxvk.conf";

    /// <summary>Size and SHA-256 of <c>x32/d3d9.dll</c> of the official DXVK release (github.com/doitsujin/dxvk, <c>dxvk-3.2.1.tar.gz</c>). The publish checks the file it ships against the same value (<c>Resurgence.Launcher.csproj</c>, <c>DxvkSha256</c>).</summary>
    public const long Size = 8101888;
    public const string Sha256 = "A55B3977BE2D0772ACDECAB9C8DD77737CA796482CC9153EBD98E4A915BCFA99";

    public static readonly DxvkPin Official = new(Size, Sha256);

    /// <summary>The <c>dxvk.conf</c> the launcher writes: without the first line the game crashes at its start, the second keeps DXVK's own texture memory low (in MB).</summary>
    public const string ConfText = "# written by the launcher for the Vulkan renderer (DXVK); it removes this file when the renderer is off\r\ndxvk.enableDescriptorHeap = False\r\nd3d9.textureMemory = 32\r\n";

    /// <summary>How long the Vulkan check may take: a driver that hangs must not hold the start.</summary>
    public static readonly TimeSpan ProbeWithin = TimeSpan.FromSeconds(15);

    // ponytail: remembered by path, size and write time, like CleanDlls: the 8 MB file is hashed once per change, not at every page that shows the game check
    static readonly ConcurrentDictionary<string, string> Hashes = new();

    /// <summary>Whether <paramref name="file"/> is exactly DXVK's <c>d3d9.dll</c> (<paramref name="pin"/>: its size and SHA-256, default <see cref="Official"/>); one that cannot be read is not. Any other <c>d3d9.dll</c> is a mod's.</summary>
    public static bool IsDll(FileInfo file, DxvkPin? pin = null)
    {
        pin ??= Official;
        try
        {
            if (!file.Exists || file.Length != pin.Size) return false;
            return Hashes.GetOrAdd($"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}", _ =>
            {
                using var s = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return Convert.ToHexString(SHA256.HashData(s));
            }).Equals(pin.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The SHA-256 (upper-case hex) of the file at <paramref name="path"/>; null when it is missing or cannot be read.</summary>
    static string? HashOf(string path)
    {
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(s));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Whether the file at <paramref name="path"/> is the <c>dxvk.conf</c> this launcher writes, byte for byte.</summary>
    static bool IsConf(string path)
    {
        try { return File.Exists(path) && File.ReadAllText(path) == ConfText; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The environment DXVK runs with: its log and its shader cache go to the launcher's data folder (<c>dxvk</c>), not into the game folder.</summary>
    public IReadOnlyDictionary<string, string> Env => new Dictionary<string, string> { ["DXVK_LOG_PATH"] = Logs, ["DXVK_SHADER_CACHE_PATH"] = Logs };

    /// <summary>DXVK's log folder; created by <see cref="Prepare"/> when DXVK is on.</summary>
    public string Logs => Path.Combine(data, "dxvk");

    /// <summary>What the last <see cref="Prepare"/> decided; null before the first start of this launcher.</summary>
    public DxvkPlan? Last { get; private set; }

    /// <summary>The state for the problem report: the last start's decision, or, before a start, what the setting says.</summary>
    public string Describe() => Last?.Text ?? (prefs.Dxvk ? "on (setting), no start yet" : prefs.DxvkFallback is { } r ? $"off, fallback: {r}" : "off (setting), no start yet");

    /// <summary>
    /// Decides the coming start and makes the game folder match: DXVK's files are put there when it runs on DXVK, and taken away otherwise, but only the files this launcher wrote (<see cref="Prefs.DxvkWritten"/>, by SHA-256). A
    /// <c>d3d9.dll</c> that is not DXVK's is never touched (the start is native); a <c>dxvk.conf</c> of the player's is never touched either, and the game then runs on DXVK with it. Logged, once per start. Never throws.
    /// </summary>
    public DxvkPlan Prepare(string folder)
    {
        var plan = Decide(folder);
        log?.LogInformation("Vulkan renderer (DXVK): {Plan}", plan.Text);
        return Last = plan;
    }

    DxvkPlan Decide(string folder)
    {
        var dll = Path.Combine(folder, Dll);
        var conf = Path.Combine(folder, Conf);
        var from = Path.Combine(source, Dll);
        // not on DXVK: the launcher's files go; a DXVK DLL of the player's own stays, and the game then runs on it: the text says so
        DxvkPlan Native(string text)
        {
            Remove(folder);
            return new(false, IsDll(new(dll), pin) ? $"{text}; a d3d9.dll identical to DXVK's that the launcher did not write stays in the game folder, the game runs on it" : text);
        }
        if (!prefs.Dxvk) return Native(prefs.DxvkFallback is { } r ? $"off, fallback: {r}" : "off, the setting is off");
        if (!IsDll(new(from), pin)) return Native(File.Exists(from) ? "native: the d3d9.dll shipped with this launcher is not the expected one" : "native: this launcher has no DXVK to install");
        if (File.Exists(dll) && !IsDll(new(dll), pin)) return new(false, "native: the game folder has another d3d9.dll");
        var check = Probe();
        if (!check.Ok) return Native("native: " + check.Text);
        var written = prefs.DxvkWritten is { } known ? known with { } : new();
        try
        {
            Directory.CreateDirectory(Logs);
            // the conf first: a DXVK without it crashes, a conf without DXVK does nothing. A conf that is there is the player's (or an earlier launcher's): it stays
            if (!File.Exists(conf))
            {
                File.WriteAllText(conf, ConfText);
                written.Conf = HashOf(conf);
            }
            if (!IsDll(new(dll), pin))
            {
                FileSwap.Replace(dll, FileSwap.ReadAll(from));
                written.Dll = HashOf(dll);
            }
            if (!written.Equals(prefs.DxvkWritten ?? new()))
            {
                prefs.DxvkWritten = written;
                save();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            prefs.DxvkWritten = written;
            return Native($"native: DXVK's files could not be put in the game folder ({e.GetType().Name} {e.HResult})");
        }
        return new(true, $"on, DXVK {Version}, {(IsConf(conf) ? "" : "player's dxvk.conf, ")}{check.Text}");
    }

    VulkanCheck Probe()
    {
        try
        {
            var task = Task.Run(vulkan ?? Vulkan.ProbeOnce);
            var limit = within ?? ProbeWithin;
            return task.Wait(limit) ? task.Result : new(null, 0, $"the Vulkan check did not finish within {limit.TotalSeconds:0} s");
        }
        catch (AggregateException e) { return new(null, 0, $"the Vulkan check failed ({e.InnerException?.GetType().Name})"); }
    }

    /// <summary>
    /// Takes the files this launcher wrote out of <paramref name="folder"/>: each only while its SHA-256 is the one recorded in <see cref="Prefs.DxvkWritten"/> (a <c>d3d9.dll</c> or <c>dxvk.conf</c> that is identical but was never recorded, or that the player changed, stays).
    /// A record whose file is gone or changed is dropped. One that is locked stays, with its record (logged).
    /// </summary>
    public void Remove(string folder)
    {
        if (prefs.DxvkWritten is not { } written) return;
        var before = new DxvkWritten { Dll = written.Dll, Conf = written.Conf };
        string? Take(string name, string? recorded)
        {
            if (recorded is null) return null;
            var path = Path.Combine(folder, name);
            if (HashOf(path) != recorded) return null; // gone, changed or not readable: not ours any more
            try
            {
                File.Delete(path);
                log?.LogInformation("Removed {File} from the game folder", name);
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log?.LogWarning("{File} could not be removed from the game folder: {Message}", name, e.Message);
                return recorded;
            }
        }
        written = new() { Dll = Take(Dll, written.Dll), Conf = Take(Conf, written.Conf) };
        if (written.Equals(before)) return;
        prefs.DxvkWritten = written.Dll is null && written.Conf is null ? null : written;
        save();
    }

    /// <summary>
    /// The game closed while it started with DXVK on: DXVK is turned off for this PC, with <paramref name="reason"/> kept (the Game settings show the box unchecked; checking it again clears the reason) and the files this launcher wrote removed from <paramref name="folder"/>.
    /// Logged. The caller tells the player once.
    /// </summary>
    public void Fallback(string folder, string reason)
    {
        (prefs.Dxvk, prefs.DxvkFallback) = (false, reason);
        save();
        Remove(folder);
        Last = new(false, $"off, fallback: {reason}");
        log?.LogWarning("Vulkan renderer (DXVK) turned off for this PC, the game closed while it started: {Reason}", reason);
    }
}

/// <summary>The <c>d3d9.dll</c> that counts as DXVK's: its size and SHA-256 (hex, any case).</summary>
public sealed record DxvkPin(long Size, string Sha256);

/// <summary>The files the launcher wrote into the game folder for DXVK, by SHA-256 (<see cref="Prefs.DxvkWritten"/>, <c>dxvk_written</c> in launcher.json); null: not written by the launcher.</summary>
public sealed record DxvkWritten
{
    public string? Dll { get; set; }
    public string? Conf { get; set; }
}
