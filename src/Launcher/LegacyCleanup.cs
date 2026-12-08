using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Resurgence.Services;

namespace Resurgence.Launcher;

/// <summary>
/// The old connection setup (the player kit the launcher had before the direct connection, #654) that a PC may still have: the marked block of the hosts file, the local certificate
/// authority in the current user's Root store, the key of its certificate in the user's key store and the kit's folder. Removed automatically and once, after a direct game session over 5 minutes that connected
/// proved the direct connection on this PC (docs/launcher.md#removing-the-old-connection-setup); Settings and the uninstall remove it too. Its state is <see cref="Prefs.OldSetupCleanup"/>.
/// </summary>
/// <param name="place">Where the parts are: <see cref="Place.Default"/> in the launcher, temporary ones in the tests.</param>
/// <param name="log">launcher.log: a line for the start of a removal and one for each part with its result.</param>
/// <param name="front">Brings the launcher's window to the front (<see cref="BringLauncherToFront"/>); none in the tests.</param>
public sealed class LegacyCleanup(Prefs prefs, Action save, LegacyCleanup.Place place, ILogger? log = null, Action? front = null) : ILegacyCleanupService
{
    public void BringLauncherToFront() => front?.Invoke();

    /// <summary>The parts, as <see cref="ILegacyCleanupService.Found"/> names them.</summary>
    public const string HostsPart = "hosts", AuthorityPart = "ca", LeafPart = "leaf";

    /// <summary>The marked lines of the kit's hosts block (the names of the older separate kit's block, so a block of any version is found).</summary>
    public const string Begin = "# >>> hunter-resurgence play (undo: play setup --remove)", End = "# <<< hunter-resurgence play";

    /// <summary>The subject of the kit's certificate authority.</summary>
    public const string CaSubject = "CN=Hunter Resurgence local CA";

    /// <summary>Where the parts are: the hosts file, the kit's folder (the certificate <c>leaf.cer</c>), the name of the certificate's key in the key store and the current user's certificate store that trusts the authority.</summary>
    public record Place(string HostsFile, string Dir, string KeyName, string Store)
    {
        public static readonly Place Default = new(Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "hunter-resurgence-play"), "hunter-resurgence-play-leaf", "Root");

        /// <summary>The certificate store. Removing an authority from Root makes Windows ask the player first; a No throws <see cref="CryptographicException"/>.</summary>
        public X509Store Open()
        {
            var s = new X509Store(Store, StoreLocation.CurrentUser);
            s.Open(OpenFlags.ReadWrite);
            return s;
        }

        /// <summary>The hosts file cannot be written without administrator rights: starts this exe again through the Windows permission prompt with exactly <c>--hosts off</c> (<see cref="RemoveHostsBlock"/>) and waits for it. A No ends quietly.</summary>
        public virtual void Elevate()
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--hosts off") { UseShellExecute = true, Verb = "runas" });
                p?.WaitForExit();
            }
            catch (Win32Exception) { } // the player said No
        }

        /// <summary>Removes the authority from the store; from Root Windows asks the player to confirm first, and a No throws <see cref="CryptographicException"/>.</summary>
        public virtual void Untrust()
        {
            // the question is a window of this thread with no owner: it opens behind the launcher, so it is brought to the front while it is open
            using var front = FrontWindow.Watch(FrontWindow.CurrentThread);
            using var s = Open();
            s.RemoveRange(Authorities(s));
        }
    }

    IReadOnlyList<string>? found;

    public IReadOnlyList<string> Found => found ??= Find(place);

    public string Folder => place.Dir;

    /// <summary>
    /// A game session has ended (<paramref name="connection"/> "direct" or null, after <paramref name="ran"/>): true when the removal runs now. Only after a direct session over <see cref="DirectMode.Lasting"/> (it proved the direct
    /// connection on this PC), while parts are left and no removal started before (<see cref="RemoveAsync"/> records its start, so it runs by itself only once).
    /// </summary>
    public bool Due(string? connection, TimeSpan ran) => connection == "direct" && ran > DirectMode.Lasting
        && prefs.OldSetupCleanup is not { Done: true } && (found = Find(place)).Count > 0;

    readonly object gate = new();
    Task<LegacyRemoval>? running;

    // off the UI thread: Windows asks for administrator rights and for the certificate while this runs. The marker is written before the first prompt, so a launcher closed in the middle never asks by itself again.
    // A removal that is still running is shared: Settings' Remove now during the automatic one waits for it and does not ask Windows a second time
    public Task<LegacyRemoval> RemoveAsync()
    {
        lock (gate)
            return running ??= Task.Run(RemoveNow).ContinueWith(t =>
            {
                lock (gate) running = null;
                return t.GetAwaiter().GetResult();
            }, TaskScheduler.Default);
    }

    LegacyRemoval RemoveNow()
    {
        prefs.OldSetupCleanup = (prefs.OldSetupCleanup ?? new()) with { Done = true };
        save();
        var r = Remove(place, log);
        found = r.Refused;
        prefs.OldSetupCleanup = prefs.OldSetupCleanup with { Removed = r.Removed, Refused = r.Refused };
        save();
        return r;
    }

    /// <summary>The parts on this PC now, each <see cref="HostsPart"/>, <see cref="AuthorityPart"/> or <see cref="LeafPart"/>. A part that cannot be looked at (a hosts file that cannot be read) is not found.</summary>
    public static IReadOnlyList<string> Find(Place p)
    {
        var parts = new List<string>();
        if (Probe(() => HasBlock(ReadHosts(p.HostsFile)))) parts.Add(HostsPart);
        if (Probe(() => { using var s = p.Open(); return Authorities(s).Count > 0; })) parts.Add(AuthorityPart);
        if (Probe(() => CngKey.Exists(p.KeyName) || Directory.Exists(p.Dir))) parts.Add(LeafPart);
        return parts;
    }

    static bool Probe(Func<bool> probe)
    {
        try { return probe(); }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }

    /// <summary>
    /// Removes every part found, each on its own: the key and the folder first (nothing to ask), then the hosts block (as administrator: <see cref="Place.Elevate"/> when the file cannot be written) and the authority
    /// (Windows asks). What is still found afterwards was refused by the player at Windows' prompt, or could not be removed: it is <see cref="LegacyRemoval.Refused"/>. Also the uninstall's step.
    /// </summary>
    public static LegacyRemoval Remove(Place p, ILogger? log = null)
    {
        var before = Find(p);
        log?.LogInformation("Removing the old connection setup: found {Parts}", before.Count == 0 ? "nothing" : string.Join(", ", before));
        var why = new Dictionary<string, string>();
        foreach (var part in new[] { LeafPart, HostsPart, AuthorityPart }.Where(before.Contains))
            try
            {
                switch (part)
                {
                    case LeafPart:
                        if (CngKey.Exists(p.KeyName)) using (var k = CngKey.Open(p.KeyName)) k.Delete();
                        if (Directory.Exists(p.Dir)) Directory.Delete(p.Dir, true);
                        break;
                    case HostsPart:
                        try { RemoveBlock(p.HostsFile); }
                        catch (UnauthorizedAccessException) { p.Elevate(); }
                        break;
                    case AuthorityPart:
                        p.Untrust();
                        break;
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException) { why[part] = $"{e.GetType().Name}: {e.Message}"; } // a No at Windows' prompt: the part stays
        var after = Find(p);
        var result = new LegacyRemoval([.. before.Except(after)], [.. before.Intersect(after)]);
        foreach (var part in before)
            if (result.Removed.Contains(part)) log?.LogInformation("Old connection setup, {Part}: removed", part);
            else log?.LogWarning("Old connection setup, {Part}: not removed ({Why})", part, why.GetValueOrDefault(part) ?? "refused at Windows' prompt, or it could not be removed");
        return result;
    }

    static X509Certificate2Collection Authorities(X509Store store) => store.Certificates.Find(X509FindType.FindBySubjectDistinguishedName, CaSubject, false);

    /// <summary>The elevated copy's command line: exactly <c>--hosts off</c>. Only this reaches the hosts edit as administrator; any other command line starts the launcher.</summary>
    public static bool IsHostsOff(string[] args) => args is ["--hosts", "off"];

    /// <summary>What the elevated copy does: removes the hosts block from the Windows hosts file and nothing else. The exit code.</summary>
    public static int RemoveHostsBlock()
    {
        try { RemoveBlock(Place.Default.HostsFile); return 0; }
        catch (Exception e) when (e is not OutOfMemoryException) { return 1; }
    }

    /// <summary>Takes the block out of the hosts file at <paramref name="path"/>, then makes Windows forget the old answers; a file without one is not written. Throws <see cref="UnauthorizedAccessException"/> without administrator rights.</summary>
    internal static void RemoveBlock(string path)
    {
        var text = ReadHosts(path);
        var next = WithoutBlock(text);
        if (next == text) return;
        File.WriteAllText(path, next, Encoding.Latin1);
        Process.Start(new ProcessStartInfo("ipconfig", "/flushdns") { CreateNoWindow = true, UseShellExecute = false })?.WaitForExit();
    }

    /// <summary>The file as text. Latin1 maps every byte to one char and back (File.ReadAllText would drop a BOM), so the player's own lines survive byte for byte; a missing file reads as empty.</summary>
    internal static string ReadHosts(string path) => File.Exists(path) ? Encoding.Latin1.GetString(File.ReadAllBytes(path)) : "";

    static string[] Lines(string text) => Regex.Split(text, "(?<=\n)").Where(l => l.Length > 0).ToArray();

    internal static bool HasBlock(string text) => Lines(text).Any(l => l.Trim() == Begin);

    /// <summary>The text without the block: every line outside it and a line of the player's inside it stay, byte for byte. Without its end line (a hand edit) the block ends at the first line that is not a <c>127.0.0.1 </c> line.</summary>
    internal static string WithoutBlock(string text)
    {
        var kept = new List<string>();
        var inside = false;
        var lines = Lines(text);
        var b = Array.FindIndex(lines, l => l.Trim() == Begin);
        var closed = b >= 0 && lines.Skip(b + 1).Any(l => l.Trim() == End);
        foreach (var l in lines)
        {
            var t = l.Trim();
            if (t == Begin) inside = true;
            else if (inside && t == End)
            {
                inside = false;
                // the block was appended after a last line without a newline (setup added one): take it away again
                if (!l.EndsWith('\n') && kept.Count > 0) kept[^1] = kept[^1].TrimEnd('\r', '\n');
            }
            else if (inside && !closed && !t.StartsWith("127.0.0.1 ")) { inside = false; kept.Add(l); } // no end line: the block stops at the first line that is not ours
            else if (!inside || !t.StartsWith("127.0.0.1 ")) kept.Add(l); // a line of the player's inside the block stays
        }
        return string.Concat(kept);
    }
}

/// <summary>The cleanup's record in launcher.json (<c>old_setup_cleanup</c>): <paramref name="Done"/> once a removal started (it is then never run by itself again, whatever came of it), and what was removed and what stayed
/// (each a part of <see cref="LegacyCleanup.Find"/>; null while it runs or when it was interrupted).</summary>
public sealed record OldSetupCleanup(bool Done = false, IReadOnlyList<string>? Removed = null, IReadOnlyList<string>? Refused = null);
