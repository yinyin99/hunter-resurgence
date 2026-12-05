using System.Diagnostics;
using System.Management;

namespace Resurgence.Tests.LauncherApp;

/// <summary>A copy of cmd.exe under a name of its own that waits a while without a window: a process the launcher's process code can look up by name, read, close and kill.
/// Only the processes of this copy, and the one <c>ping.exe</c> each of them waits for (told by a number only this stand-in uses), are ever ended.</summary>
sealed class ProbeProcess : IDisposable
{
    static int counter = 20000;

    readonly TempDir dir = new("probe-");
    readonly int marker = Interlocked.Increment(ref counter);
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

    public ProcessStartInfo Info(string extra = "") => new(Exe, $"/c ping -n 40 -l {marker} 127.0.0.1 >nul & rem " + extra) { UseShellExecute = false, CreateNoWindow = true };

    public Process Start(string extra = "") => Process.Start(Info(extra))!;

    public void Dispose()
    {
        foreach (var p in Process.GetProcessesByName(Name))
        {
            try { if (string.Equals(p.MainModule?.FileName, Exe, StringComparison.OrdinalIgnoreCase)) { p.Kill(true); p.WaitForExit(5000); } }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            p.Dispose();
        }
        EndPings();
        dir.Dispose();
    }

    // a ping whose stand-in was ended first (by the test) is left behind by Windows: found by its own number
    void EndPings()
    {
        try
        {
            using var s = new ManagementObjectSearcher($"SELECT ProcessId FROM Win32_Process WHERE Name = 'PING.EXE' AND CommandLine LIKE '%-l {marker} 127.0.0.1%'");
            foreach (var o in s.Get())
                using (o)
                    try { using var p = Process.GetProcessById(Convert.ToInt32(o["ProcessId"])); p.Kill(); }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        catch (ManagementException) { }
    }
}
