using System.Runtime.InteropServices;

namespace Resurgence.Launcher;

/// <summary>
/// What <see cref="Vulkan.Probe"/> found: the Vulkan device DXVK would run on (<paramref name="Device"/>, its <paramref name="ApiVersion"/> packed as Vulkan packs it), or why there is none (<paramref name="Failure"/>).
/// </summary>
public sealed record VulkanCheck(string? Device, uint ApiVersion, string? Failure = null)
{
    public bool Ok => Failure is null;

    /// <summary>The API version as <c>1.3.289</c>.</summary>
    public string Api => $"{ApiVersion >> 22}.{(ApiVersion >> 12) & 0x3FF}.{ApiVersion & 0xFFF}";

    /// <summary>For the log and the problem report: the device and its API version, or the failure.</summary>
    public string Text => Failure ?? $"{Device}, Vulkan {Api}";

    /// <summary>The PC has a GPU but none of API 1.4 or more (<see cref="Vulkan.Pick"/>): a newer graphics driver may fix it, the Game settings say so. Not for a PC whose only devices are software or virtual ones.</summary>
    public bool TooOld => Failure?.StartsWith(Vulkan.NoGpu, StringComparison.Ordinal) == true;
}

/// <summary>
/// The pre-flight of the Vulkan renderer (docs/launcher.md#vulkan-renderer-dxvk): DXVK 3.x needs a Vulkan 1.4 device (its 3.0 release notes: "a driver recent enough to support Vulkan 1.4 is now also needed"; on a 1.3 driver the game dies a few seconds after its start, #1663). The question is asked in a child process of the launcher's own exe (<see cref="ProbeOnce"/>, once per launcher
/// run): a driver that crashes or hangs in it costs that process, never the launcher, and the start is native with the reason logged. The child (<see cref="Answer"/>) loads the PC's Vulkan loader (<c>vulkan-1.dll</c> of the system folder), creates
/// an instance, lists the physical devices and wants one that is a discrete or integrated GPU with an API version of 1.4 or more (every device the loader lists is named, with its API version, in the failure text of <see cref="Pick"/>); the 32-bit loader the game uses (<c>vulkan-1.dll</c> of the 32-bit system folder) must exist too. ponytail: the
/// 32-bit driver itself is not asked, a PC that lacks it shows only when the game fails to start (the fallback of <see cref="Dxvk.Fallback"/> then turns the renderer off).
/// </summary>
public static class Vulkan
{
    /// <summary>Vulkan 1.4.0, as the API version is packed. DXVK's wiki lists the extensions and features of 3.x too (maintenance5 and 6, robustness2, ...): the API version stands for them.</summary>
    public const uint Required = (1u << 22) | (4u << 12);

    /// <summary>How the failure of <see cref="Pick"/> starts when a GPU was found below 1.4 (<see cref="VulkanCheck.TooOld"/>); with no GPU at all it starts <c>no Vulkan GPU</c>.</summary>
    internal const string NoGpu = "no Vulkan 1.4 GPU";

    const uint Integrated = 1, Discrete = 2;

    /// <summary>The command-line argument of the probe process: <c>--vulkan-probe &lt;answer file&gt;</c> (<see cref="Answer"/>), handled before anything else of the launcher starts.</summary>
    public const string Argument = "--vulkan-probe";

    /// <summary>How long the probe process may take before it is ended.</summary>
    public static readonly TimeSpan Within = TimeSpan.FromSeconds(10);

    static readonly Lazy<VulkanCheck> Once = new(Child);

    /// <summary>The PC's check, asked of a child process once per launcher run and kept (a failure too: the next start does not wait for a hung driver again). Never throws.</summary>
    public static VulkanCheck ProbeOnce() => Once.Value;

    static VulkanCheck Child()
    {
        var file = Path.Combine(Path.GetTempPath(), $"hunter-resurgence-vulkan-{Guid.NewGuid():N}.txt");
        try
        {
            using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, $"{Argument} \"{file}\"") { UseShellExecute = false, CreateNoWindow = true });
            if (child is null) return new(null, 0, "the Vulkan check could not be started");
            if (!child.WaitForExit(Within))
            {
                child.Kill(true);
                return new(null, 0, $"the Vulkan check did not finish within {Within.TotalSeconds:0} s");
            }
            return Read(file) ?? new(null, 0, $"the Vulkan check ended without an answer (exit code {unchecked((uint)child.ExitCode)})");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new(null, 0, $"the Vulkan check failed ({e.GetType().Name})");
        }
        finally { try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>What the probe process answers, as a file: <c>ok</c>, the API version and the device name, or <c>no</c> and the reason.</summary>
    internal static string Write(VulkanCheck check) => check.Ok ? $"ok\n{check.ApiVersion}\n{check.Device}" : $"no\n{check.Failure}";

    internal static VulkanCheck? Read(string file)
    {
        if (!File.Exists(file)) return null;
        var lines = File.ReadAllText(file).Split('\n');
        return lines is ["ok", var api, var device] && uint.TryParse(api, out var version) ? new(device, version) : lines is ["no", var why] && why.Length > 0 ? new(null, 0, why) : null;
    }

    /// <summary>The probe process: asks this PC and writes the answer to <paramref name="file"/>.</summary>
    public static void Answer(string file) => File.WriteAllText(file, Write(Probe()));

    /// <summary>The probe in this process. Never throws: any failure of the loader or a driver is the result's <see cref="VulkanCheck.Failure"/>.</summary>
    public static VulkanCheck Probe()
    {
        try { return Run(); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException or MarshalDirectiveException or SEHException)
        {
            return new(null, 0, $"the Vulkan probe failed ({e.GetType().Name})");
        }
    }

    static VulkanCheck Run()
    {
        var path = Path.Combine(Environment.SystemDirectory, "vulkan-1.dll");
        if (!NativeLibrary.TryLoad(path, out var lib)) return new(null, 0, "no vulkan-1.dll on this PC");
        if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "vulkan-1.dll"))) return new(null, 0, "no 32-bit vulkan-1.dll on this PC (the game is a 32-bit program)");
        T Export<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, name));
        var create = Export<CreateInstance>("vkCreateInstance");
        var info = new InstanceInfo { Type = 1 }; // VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO, nothing else set: no layers, no extensions, Vulkan 1.0 application
        if (create(ref info, 0, out var instance) != 0) return new(null, 0, "Vulkan could not create an instance");
        try
        {
            var enumerate = Export<EnumerateDevices>("vkEnumeratePhysicalDevices");
            uint count = 0;
            if (enumerate(instance, ref count, null) != 0 || count == 0) return new(null, 0, "Vulkan lists no device");
            var devices = new nint[count];
            if (enumerate(instance, ref count, devices) is not (0 or 5)) return new(null, 0, "Vulkan could not list its devices"); // 5: VK_INCOMPLETE, the devices that fit
            var properties = Export<GetProperties>("vkGetPhysicalDeviceProperties");
            var found = new List<(string Name, uint Api, uint Type)>();
            var buffer = Marshal.AllocHGlobal(1024); // VkPhysicalDeviceProperties is 824 bytes: apiVersion at 0, deviceType at 16, deviceName (256 bytes) at 20
            try
            {
                foreach (var device in devices.Take((int)count))
                {
                    properties(device, buffer);
                    found.Add((Marshal.PtrToStringAnsi(buffer + 20) ?? "unknown", (uint)Marshal.ReadInt32(buffer, 0), (uint)Marshal.ReadInt32(buffer, 16)));
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
            return Pick(found);
        }
        finally { Export<DestroyInstance>("vkDestroyInstance")(instance, 0); }
    }

    /// <summary>The device DXVK is run on: of the discrete and integrated GPUs with Vulkan 1.4 or more, the discrete one first; none: the failure names every device found with its API version.</summary>
    internal static VulkanCheck Pick(IReadOnlyList<(string Name, uint Api, uint Type)> found)
    {
        var fit = found.Where(d => d.Api >= Required && d.Type is Integrated or Discrete).OrderByDescending(d => d.Type == Discrete).ThenByDescending(d => d.Api).ToList();
        if (fit.Count > 0) return new(fit[0].Name, fit[0].Api);
        var seen = string.Join("; ", found.Select(d => $"{d.Name} {new VulkanCheck(null, d.Api).Api}" + (d.Type is Integrated or Discrete ? "" : " (not a GPU)")));
        return new(null, 0, $"{(found.Any(d => d.Type is Integrated or Discrete) ? NoGpu : "no Vulkan GPU")} (found: {seen})");
    }

    [StructLayout(LayoutKind.Sequential)]
    struct InstanceInfo
    {
        public int Type;
        public nint Next;
        public uint Flags;
        public nint Application;
        public uint Layers;
        public nint LayerNames;
        public uint Extensions;
        public nint ExtensionNames;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int CreateInstance(ref InstanceInfo info, nint allocator, out nint instance);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int EnumerateDevices(nint instance, ref uint count, [In, Out] nint[]? devices);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void GetProperties(nint device, nint properties);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void DestroyInstance(nint instance, nint allocator);
}
