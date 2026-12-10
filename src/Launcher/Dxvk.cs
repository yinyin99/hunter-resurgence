using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace Resurgence.Launcher;

/// <summary>What <see cref="Dxvk.Prepare"/> decided for one start: <paramref name="On"/> the game runs on DXVK, <paramref name="Text"/> the state and why, for launcher.log, runs.json and the problem report.</summary>
public sealed record DxvkPlan(bool On, string Text);

/// <summary>
/// The Vulkan renderer (docs/launcher.md#vulkan-renderer-dxvk, #1637): DXVK's 32-bit <c>d3d9.dll</c> next to the game's exe replaces the game's Direct3D 9, which keeps a system-memory copy of every texture inside the 4 GB of the 32-bit game.
/// On by default (<see cref="Prefs.Dxvk"/>), when the PC can run it: before each start the PC is asked for a Vulkan 1.3 device (<see cref="Vulkan.Probe"/>), the DLL shipped with the launcher is the pinned one (<see cref="Sha256"/>, the official
/// release's) and the game folder has no other <c>d3d9.dll</c> or <c>dxvk.conf</c>. Then the two files are put there; in any other case they are taken away again, and the game starts on its own Direct3D 9.
/// A game that closes while it starts with DXVK on turns it off for this PC (<see cref="Fallback"/>); the player turns it on again in the Game settings.
/// </summary>
/// <param name="prefs">The player's choices: <see cref="Prefs.Dxvk"/> and what the fallback wrote.</param>
/// <param name="save">Writes <paramref name="prefs"/>.</param>
/// <param name="source">The folder of the launcher that holds the DLL to copy (<c>dxvk</c> next to the launcher's exe).</param>
/// <param name="data">The launcher's data folder: DXVK's own log and state cache are written to its <c>dxvk</c> folder, not into the game folder.</param>
/// <param name="vulkan">The PC's Vulkan check; default <see cref="Vulkan.Probe"/>, given at most <see cref="ProbeWithin"/>.</param>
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
    public static readonly TimeSpan ProbeWithin = TimeSpan.FromSeconds(10);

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

    /// <summary>Whether the file at <paramref name="path"/> is the <c>dxvk.conf</c> this launcher writes, byte for byte.</summary>
    static bool IsConf(string path)
    {
        try { return File.Exists(path) && File.ReadAllText(path) == ConfText; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The environment DXVK runs with: its log and its state cache go to the launcher's data folder (<c>dxvk</c>), not into the game folder.</summary>
    public IReadOnlyDictionary<string, string> Env => new Dictionary<string, string> { ["DXVK_LOG_PATH"] = Logs, ["DXVK_STATE_CACHE_PATH"] = Logs };

    /// <summary>DXVK's log folder; created by <see cref="Prepare"/> when DXVK is on.</summary>
    public string Logs => Path.Combine(data, "dxvk");

    /// <summary>What the last <see cref="Prepare"/> decided; null before the first start of this launcher.</summary>
    public DxvkPlan? Last { get; private set; }

    /// <summary>The state for the problem report: the last start's decision, or, before a start, what the setting says.</summary>
    public string Describe() => Last?.Text ?? (prefs.Dxvk ? "on (setting), no start yet" : prefs.DxvkFallback is { } r ? $"off, fallback: {r}" : "off (setting), no start yet");

    /// <summary>
    /// Decides the coming start and makes the game folder match: DXVK's files are put there when it runs on DXVK, and taken away (only when they are exactly the ones written here) otherwise. A <c>d3d9.dll</c> or <c>dxvk.conf</c> that is not ours
    /// is never touched: the start is native. Logged, once per start. Never throws.
    /// </summary>
    public DxvkPlan Prepare(string folder)
    {
        var plan = Decide(folder);
        log?.LogInformation("Vulkan renderer (DXVK): {Plan}", plan.Text);
        return Last = plan;
    }

    DxvkPlan Decide(string folder)
    {
        if (!prefs.Dxvk)
        {
            Remove(folder);
            return new(false, prefs.DxvkFallback is { } r ? $"off, fallback: {r}" : "off, the setting is off");
        }
        var dll = Path.Combine(folder, Dll);
        var conf = Path.Combine(folder, Conf);
        var from = Path.Combine(source, Dll);
        if (!IsDll(new(from), pin))
        {
            Remove(folder);
            return new(false, File.Exists(from) ? "native: the d3d9.dll shipped with this launcher is not the expected one" : "native: this launcher has no DXVK to install");
        }
        if (File.Exists(dll) && !IsDll(new(dll), pin)) return new(false, "native: the game folder has another d3d9.dll");
        if (File.Exists(conf) && !IsConf(conf)) return new(false, "native: the game folder has another dxvk.conf");
        var check = Probe();
        if (!check.Ok)
        {
            Remove(folder);
            return new(false, "native: " + check.Text);
        }
        try
        {
            Directory.CreateDirectory(Logs);
            // the conf first: a DXVK without it crashes, a conf without DXVK does nothing
            if (!IsConf(conf)) File.WriteAllText(conf, ConfText);
            if (!IsDll(new(dll), pin)) FileSwap.Replace(dll, FileSwap.ReadAll(from));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Remove(folder);
            return new(false, $"native: DXVK's files could not be put in the game folder ({e.GetType().Name} {e.HResult})");
        }
        return new(true, $"on, DXVK {Version}, {check.Text}");
    }

    VulkanCheck Probe()
    {
        try
        {
            var task = Task.Run(vulkan ?? Vulkan.Probe);
            var limit = within ?? ProbeWithin;
            return task.Wait(limit) ? task.Result : new(null, 0, $"the Vulkan check did not finish within {limit.TotalSeconds:0} s");
        }
        catch (AggregateException e) { return new(null, 0, $"the Vulkan check failed ({e.InnerException?.GetType().Name})"); }
    }

    /// <summary>Takes DXVK's files out of <paramref name="folder"/>: the <c>d3d9.dll</c> only when it is the official one, the <c>dxvk.conf</c> only when it is the one this launcher writes. One that is locked stays (logged).</summary>
    public void Remove(string folder)
    {
        foreach (var (path, ours) in new[] { (Path.Combine(folder, Dll), IsDll(new(Path.Combine(folder, Dll)), pin)), (Path.Combine(folder, Conf), IsConf(Path.Combine(folder, Conf))) })
        {
            if (!ours) continue;
            try
            {
                File.Delete(path);
                log?.LogInformation("Removed {File} from the game folder", Path.GetFileName(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log?.LogWarning("{File} could not be removed from the game folder: {Message}", Path.GetFileName(path), e.Message); }
        }
    }

    /// <summary>
    /// The game closed while it started with DXVK on: DXVK is turned off for this PC, with <paramref name="reason"/> kept (the Game settings show the box unchecked; checking it again clears the reason) and its files removed from <paramref name="folder"/>.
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
