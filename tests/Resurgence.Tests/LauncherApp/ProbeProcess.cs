using System.Diagnostics;
using System.Management;
using System.Security.AccessControl;
using System.Security.Principal;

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

    /// <summary>Takes the right to end it (and every other write) away from everybody but the handle <paramref name="p"/> already holds: a process Windows refuses to let the launcher end (OpenProcess for PROCESS_TERMINATE: access denied), as a game that runs elevated or is guarded by something. The test ends it through its own handle.</summary>
    public static void RefuseEnding(Process p)
    {
        const int DaclInformation = 4, ReadOnly = 1048576 + 4096 + 1024 + 16; // SYNCHRONIZE, PROCESS_QUERY_LIMITED_INFORMATION, PROCESS_QUERY_INFORMATION, PROCESS_VM_READ: what reading its command line needs; no PROCESS_TERMINATE
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var acl = new RawAcl(GenericAcl.AclRevision, 1);
        acl.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, ReadOnly, everyone, false, null));
        var descriptor = new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent, null, null, null, acl);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        if (!SetKernelObjectSecurity(p.Handle, DaclInformation, bytes)) throw new System.ComponentModel.Win32Exception();
    }

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    static extern bool SetKernelObjectSecurity(nint handle, int information, byte[] descriptor);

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
