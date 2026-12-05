using System.Diagnostics;

namespace Resurgence.Tests.LauncherApp;

/// <summary>A copy of cmd.exe under a name of its own that waits a while without a window: a process the launcher's process code can look up by name, read, close and kill.
/// Only the processes of this copy are ever ended (a real process of the same name is not).</summary>
sealed class ProbeProcess : IDisposable
{
    readonly TempDir dir = new("probe-");
    public string Exe { get; }
    public string Name { get; }

    public ProbeProcess(string? name = null, string? folder = null)
    {
        Name = name ?? "probe" + Guid.NewGuid().ToString("N")[..9];
        var where = folder ?? dir.Path;
        Directory.CreateDirectory(where);
        Exe = Path.Combine(where, Name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Exe);
    }

    public ProcessStartInfo Info(string extra = "") => new(Exe, "/c ping -n 40 127.0.0.1 >nul & rem " + extra) { UseShellExecute = false, CreateNoWindow = true };

    public Process Start(string extra = "") => Process.Start(Info(extra))!;

    public void Dispose()
    {
        foreach (var p in Process.GetProcessesByName(Name))
        {
            try { if (string.Equals(p.MainModule?.FileName, Exe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            p.Dispose();
        }
        dir.Dispose();
    }
}
