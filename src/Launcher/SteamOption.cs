using System.Text;
using Microsoft.Extensions.Logging;
using Resurgence.Services;
using Velopack.Locators;

namespace Resurgence.Launcher;

/// <summary>The game's Steam launch option: the line, the write into <c>localconfig.vdf</c> (docs/launcher.md#start-it-from-steam) and the restore on uninstall. Steam must be closed while these run.</summary>
static class SteamOption
{
    const string BackupSuffix = ".launcher-backup";
    static readonly UTF8Encoding Utf8 = new(false, true); // invalid bytes would be replaced and so changed: refuse them

    public static string Line(string exe) => $"\"{exe}\" %command%";

    /// <summary>The exe at the root of the Velopack install folder (it stays when updates replace <c>current\</c>); null when this launcher was not installed by the Setup.</summary>
    public static string? StableExe() =>
        VelopackLocator.IsCurrentSet && VelopackLocator.Current is { CurrentlyInstalledVersion: not null, RootAppDir: { } root } ? RootExe(root) : null;

    /// <summary>The root's own exe: Velopack names it after the package title, not the main exe, so it is the one exe there besides <c>Update.exe</c>.</summary>
    public static string? RootExe(string root) =>
        Directory.Exists(root) && Directory.GetFiles(root, "*.exe").Where(f => !Path.GetFileName(f).Equals("Update.exe", StringComparison.OrdinalIgnoreCase)).ToArray() is [var exe] ? exe : null;

    static string Read(string vdf)
    {
        try { return Utf8.GetString(FileSwap.ReadAll(vdf)); }
        catch (DecoderFallbackException e) { throw new FormatException(e.Message, e); }
    }

    static void Write(string vdf, string text, ILogger? log, bool backup = false)
    {
        try
        {
            if (backup && !File.Exists(vdf + BackupSuffix)) File.WriteAllBytes(vdf + BackupSuffix, FileSwap.ReadAll(vdf));
            FileSwap.Replace(vdf, Utf8.GetBytes(text));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { FileSwap.Failed(log, vdf, e); throw; } // the dialog says so; the log keeps the cause
    }

    /// <summary>The option of <paramref name="appId"/> in <paramref name="vdf"/>; FormatException when the file cannot be parsed.</summary>
    public static string? Current(string vdf, string appId) => SteamVdf.Get(Read(vdf), appId);

    /// <summary>Sets the option to <paramref name="line"/>: the file is parsed and edited in memory first (an unparseable file is not touched), a copy of the original is kept next to it before the first write,
    /// and what was there is noted in <paramref name="prefs"/> (saved by <paramref name="save"/> before the write) unless it was our line.</summary>
    public static void Set(string vdf, string appId, string line, Prefs prefs, Action save, ILogger? log = null)
    {
        var text = Read(vdf);
        var current = SteamVdf.Get(text, appId);
        if (current == line) return;
        var edited = SteamVdf.Set(text, appId, line);
        if (current != prefs.SteamOptionSet) prefs.SteamOptionBefore = current;
        (prefs.SteamOptionSet, prefs.SteamOptionFile) = (line, vdf);
        save();
        Write(vdf, edited, log, backup: true);
    }

    /// <summary>Puts the previous option back (or removes ours) in the file we wrote, only while the option still is the line we wrote; either way the note in <paramref name="prefs"/> is cleared.</summary>
    public static void Restore(string appId, Prefs prefs, Action save, ILogger? log = null)
    {
        if (prefs.SteamOptionSet is not { } ours || prefs.SteamOptionFile is not { } vdf) return;
        var text = Read(vdf);
        if (SteamVdf.Get(text, appId) == ours) Write(vdf, SteamVdf.Set(text, appId, prefs.SteamOptionBefore), log);
        (prefs.SteamOptionSet, prefs.SteamOptionBefore, prefs.SteamOptionFile) = (null, null, null);
        save();
    }

    /// <summary>Velopack's uninstall step, in two parts so that it can run last (it may wait for the player and for Steam, and the hook is stopped after 30 seconds): this loads what was noted and returns the restore
    /// (null: nothing was written). Steam saves its own copy when it exits, so a running Steam is closed first by <paramref name="closeSteam"/> (true: it is closed); without that the option stays.</summary>
    public static Action? Uninstall(string prefsPath, Settings settings, Func<bool> steamRunning, Func<bool> closeSteam)
    {
        var prefs = Prefs.Load(prefsPath);
        if (prefs.SteamOptionSet is null || settings.SteamAppId is not { } id) return null;
        return () =>
        {
            if (steamRunning() && !closeSteam()) return;
            Restore(id, prefs, () => { if (File.Exists(prefsPath)) prefs.Save(prefsPath); }); // the data folder may be gone by now: never make it again
        };
    }
}

/// <summary>What the dialog's service asks of this PC's Steam; a test gives its own.</summary>
/// <param name="Vdf">Steam's settings file of the signed-in user; null when there is none.</param>
/// <param name="Running">Steam runs.</param>
/// <param name="Shutdown">Asks Steam to exit and waits for the time given; true when it is gone.</param>
/// <param name="Start">Starts Steam minimized.</param>
sealed record SteamOnPc(Func<string?> Vdf, Func<bool> Running, Func<TimeSpan, bool> Shutdown, Func<bool> Start)
{
    public static SteamOnPc Real { get; } = new(() => Steam.LocalConfig(Steam.InstallPath(), Steam.ActiveAccount()), Steam.Running, Steam.Shutdown, Steam.StartSilent);
}

/// <summary>The dialog's service on this PC.</summary>
sealed class LauncherSteamOption(LauncherEnv env, Func<string?> stableExe, SteamOnPc? pc = null) : ISteamOptionService
{
    readonly SteamOnPc steam = pc ?? SteamOnPc.Real;

    string? Vdf() => steam.Vdf();

    SteamOptionInfo Info()
    {
        var exe = stableExe();
        var line = SteamOption.Line(exe ?? Environment.ProcessPath!);
        string? current = null;
        var can = false;
        if (exe is not null && env.Settings.SteamAppId is { } id && Vdf() is { } vdf)
            try { (current, can) = (SteamOption.Current(vdf, id), true); }
            catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException) { } // left alone: the dialog says so
        return new(line, exe is not null, can, current, can && current == line, steam.Running());
    }

    public Task<SteamOptionInfo> ReadAsync() => Task.Run(Info);

    public Task<(Result Result, bool Restarted)> SetAsync() => Task.Run(() =>
    {
        var info = Info();
        if (info.Ours) return (Result.Success, false); // nothing to write, Steam stays open
        if (!info.CanSet || Vdf() is not { } vdf) return (Result.Fail(Texts.S("Steam.Unreadable")), false);
        if (info.Running && !steam.Shutdown(TimeSpan.FromSeconds(30))) return (Result.Fail(Texts.S("Steam.NoClose")), false);
        try { SteamOption.Set(vdf, env.Settings.SteamAppId!, info.Line, env.Prefs, env.Save, env.Log); return (Result.Success, info.Running && steam.Start()); } // Steam shows its own window; if it does not start, the Start button does
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException) { return (Result.Fail(Texts.S("Steam.Unreadable")), false); }
    });

    public Task<bool> DueAsync() => Task.Run(() =>
    {
        var p = env.Prefs;
        if (p.SteamOptionNever || p.SteamOptionAsked > DateTimeOffset.UtcNow.AddDays(-1)) return false;
        var info = Info();
        if (!info.CanSet || info.Ours) return false;
        p.SteamOptionAsked = DateTimeOffset.UtcNow;
        env.Save();
        return true;
    });

    public void NotAgain() { env.Prefs.SteamOptionNever = true; env.Save(); }
}
