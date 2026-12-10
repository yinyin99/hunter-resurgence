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
}

/// <summary>
/// The pre-flight of the Vulkan renderer (docs/launcher.md#vulkan-renderer-dxvk): DXVK 2 and later needs a Vulkan 1.3 device. Loads the PC's Vulkan loader (<c>vulkan-1.dll</c> of the system folder), creates an instance, lists the
/// physical devices and wants one that is a discrete or integrated GPU with an API version of 1.3 or more. ponytail: this is the launcher's own 64-bit loader and driver; the 32-bit game uses the 32-bit ones, which a PC lacking them
/// shows only when the game fails to start (the fallback of <see cref="Dxvk.Fallback"/> then turns the renderer off).
/// </summary>
public static class Vulkan
{
    /// <summary>Vulkan 1.3.0, as the API version is packed.</summary>
    public const uint Required = (1u << 22) | (3u << 12);

    const uint Integrated = 1, Discrete = 2;

    /// <summary>The probe. Never throws: any failure of the loader or a driver is the result's <see cref="VulkanCheck.Failure"/>.</summary>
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

    /// <summary>The device DXVK is run on: of the discrete and integrated GPUs with Vulkan 1.3 or more, the discrete one first; none: the failure names what was found.</summary>
    internal static VulkanCheck Pick(IReadOnlyList<(string Name, uint Api, uint Type)> found)
    {
        var fit = found.Where(d => d.Api >= Required && d.Type is Integrated or Discrete).OrderByDescending(d => d.Type == Discrete).ThenByDescending(d => d.Api).ToList();
        if (fit.Count > 0) return new(fit[0].Name, fit[0].Api);
        var seen = string.Join("; ", found.Select(d => $"{d.Name} {new VulkanCheck(null, d.Api).Api}" + (d.Type is Integrated or Discrete ? "" : " (not a GPU)")));
        return new(null, 0, $"no Vulkan 1.3 GPU (found: {seen})");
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
