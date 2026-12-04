using System.ComponentModel;
using System.Diagnostics;
using System.Resources;

namespace Resurgence.Launcher;

/// <summary>The player kit's shared parts: its texts (the <c>Kit.*</c> keys of src/Ui/Strings.resx), the hosts edit that needs administrator rights and the command line that asks for it.</summary>
static class Kit
{
    static readonly ResourceManager Rm = new(typeof(Resurgence.Ui.Strings).FullName!, typeof(Resurgence.Ui.Strings).Assembly);

    public static string S(string key) => Rm.GetString(key) ?? throw new KeyNotFoundException("no string " + key);

    public static string F(string key, params object[] args) => string.Format(S(key), args);

    /// <summary>The elevated copy's command line: exactly <c>--hosts on</c> or <c>--hosts off</c> (true, false), any other line is null. Only this reaches the hosts edit as administrator.</summary>
    public static bool? HostsArgument(string[] args) => args is ["--hosts", "on"] ? true : args is ["--hosts", "off"] ? false : null;

    /// <summary>What the elevated copy does: edits the hosts file and nothing else. The exit code.</summary>
    public static int EditHosts(bool on)
    {
        try { Hosts.ApplyAndFlush(Hosts.DefaultPath, on ? KitSettings.Load().Hosts : null); return 0; }
        catch (Exception e) when (e is not OutOfMemoryException) { return 1; }
    }

    /// <summary>Edits the hosts file. Without administrator rights, starts this exe again with "--hosts on|off" through the UAC prompt: that copy only edits the file, so the certificate steps stay in the user's own session.
    /// When the block is still wrong after that, the message names the cause: the player refused the prompt (<paramref name="elevate"/> throws <see cref="Win32Exception"/>), the file is read-only (even administrator cannot write it), else a security program
    /// blocked or undid the edit (named by <paramref name="products"/>, the antivirus products Windows reports).</summary>
    public static void SetHosts(bool on, string[]? hosts, string? hostsFile = null, Action<bool>? elevate = null, Func<IEnumerable<string>>? products = null)
    {
        var path = hostsFile ?? Hosts.DefaultPath;
        try { Hosts.ApplyAndFlush(path, hosts); return; }
        catch (UnauthorizedAccessException) { }
        if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly)) throw new InvalidOperationException(F("Kit.HostsReadOnly", path));
        try { (elevate ?? Elevate)(on); }
        catch (Win32Exception) { throw new InvalidOperationException(S("Kit.HostsRefused")); }
        if (Hosts.Has(Hosts.Read(path)) == on) return;
        string[] names;
        try { names = [.. (products ?? Diagnostics.Antivirus)().Distinct()]; }
        catch (Exception e) when (e is not OutOfMemoryException) { names = []; } // the read is only a hint
        throw new InvalidOperationException(S("Kit.HostsBlocked") + (names.Length == 0 ? "" : " " + F("Kit.HostsProducts", string.Join(", ", names))));
    }

    static void Elevate(bool on)
    {
        using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, on ? "--hosts on" : "--hosts off") { UseShellExecute = true, Verb = "runas" });
        p?.WaitForExit();
    }
}
