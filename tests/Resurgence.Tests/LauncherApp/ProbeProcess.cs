using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Resurgence.Tests.LauncherApp;

/// <summary>A copy of cmd.exe under a name of its own that waits without a window until it is ended or the <see cref="Process"/> the test holds is disposed: a process the launcher's process code can look up by name, read, close and kill.
/// It waits on its standard input (<c>set /p</c>), whose pipe only the test's own <see cref="Process"/> keeps open, so nothing but the test ends it (a timer or a child such as <c>ping</c> can end early or be left behind).</summary>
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

    public ProcessStartInfo Info(string extra = "") => With("/c set /p x= & rem " + extra);

    ProcessStartInfo With(string arguments, bool output = false) => new(Exe, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = output };

    /// <summary>Starts it and returns once it runs its commands: it prints a line first, so Windows has finished loading it (a process just created cannot have its modules read yet, and the launcher reads an old program's path from them).</summary>
    public Process Start(string extra = "")
    {
        var p = Process.Start(With("/c echo.& set /p x= & rem " + extra, output: true))!;
        p.StandardOutput.ReadLine();
        return p;
    }

    /// <summary>Takes the right to end it (and every other write) away from everybody but the handle <paramref name="p"/> already holds: a process Windows refuses to let the launcher end (OpenProcess for PROCESS_TERMINATE: access denied), as a game that runs elevated or is guarded by something. The test ends it through its own handle.
    /// <paramref name="everything"/>: no right at all is left (not even PROCESS_QUERY_LIMITED_INFORMATION): a process the launcher can neither read nor end, #1552.</summary>
    public static void RefuseEnding(Process p, bool everything = false)
    {
        const int DaclInformation = 4, ReadOnly = 1048576 + 4096 + 1024 + 16; // SYNCHRONIZE, PROCESS_QUERY_LIMITED_INFORMATION, PROCESS_QUERY_INFORMATION, PROCESS_VM_READ: what reading its command line needs; no PROCESS_TERMINATE
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var acl = new RawAcl(GenericAcl.AclRevision, 1);
        if (!everything) acl.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, ReadOnly, everyone, false, null));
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
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { } // AggregateException: a copy that is still ending and that the test made unendable
            p.Dispose();
        }
        dir.Dispose();
    }
}
