using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Resurgence.Launcher;

/// <summary>
/// The result of the game's own connect request in a direct start (#1150), read from the running game's memory, never written: the HTTP status the game got (0: no reply came back) and, for a failed request, the Windows error code
/// the game keeps beside it while its error page shows (it writes that code to no log). Read only from a game the launcher started through the patches, so from the known exe (the one of <see cref="LogLock.Known"/>) only:
/// any other exe is started as it is and has no reader (<see cref="GameProcess.Read"/>). The game client is reached from the image base through three pointers, each checked before it is followed.
/// </summary>
/// <param name="Client">Offset from the image base of the game's pointer to its client object.</param>
/// <param name="Connection">Offset in the client object of its pointer to the connection.</param>
/// <param name="GameClient">Offset in the connection of its pointer to the game client.</param>
/// <param name="Status">Offset in the game client of its request's HTTP status; the Windows error follows it (4 bytes each).</param>
public sealed record GameConnect(uint Client, uint Connection, uint GameClient, uint Status)
{
    /// <summary>The same exe as the log lock.</summary>
    public static readonly GameConnect Known = new(Client: 16310264, Connection: 216, GameClient: 328, Status: 628);

    /// <summary>How long a direct start's game is read at most, from its start: the game's own connect and send time-outs are 30 s each.</summary>
    public static readonly TimeSpan Within = TimeSpan.FromSeconds(90);

    /// <summary>The wait between two reads: <see cref="FastEvery"/> for the first <see cref="FastFor"/> (a failed game may exit soon after its failure), then <see cref="Every"/>.</summary>
    public static readonly TimeSpan FastEvery = TimeSpan.FromMilliseconds(50), FastFor = TimeSpan.FromSeconds(15), Every = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The connect result now, when it is a finished one: an HTTP status from 100 to 599 without error, or status 0 with a Windows error. Null for anything else: before the request (both 0), while the request object still holds
    /// what its memory held before (any other pair), while a pointer on the way is null or no plausible address, or when the memory cannot be read. Never throws.
    /// </summary>
    public ConnectResult? Read(GameProcess game)
    {
        if (game.Read is not { } read || game.Image == 0) return null;
        try
        {
            uint? Pointer(uint at) => read(at, 4) is { } b && BitConverter.ToUInt32(b) is var p and >= 65536 and < 4294901760u ? p : null;
            if (Pointer(game.Image + Client) is not { } client || Pointer(client + Connection) is not { } connection || Pointer(connection + GameClient) is not { } gameClient) return null;
            if (read(gameClient + Status, 8) is not { } v) return null;
            var (status, error) = (BitConverter.ToInt32(v, 0), BitConverter.ToUInt32(v, 4));
            return status is >= 100 and <= 599 && error == 0 || status == 0 && error != 0 ? new(status, error) : null;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or ObjectDisposedException) { return null; }
    }

    /// <summary>
    /// Reads <paramref name="game"/> until the same finished result (<see cref="Read"/>) is read twice in a row (returned), the game has exited (then the last read counts when it was a finished one, null otherwise) or
    /// <see cref="Within"/> has passed by <paramref name="elapsed"/> (null), with <paramref name="wait"/> of the given time between two reads. Never throws.
    /// </summary>
    public async Task<ConnectResult?> WatchAsync(GameProcess game, Func<TimeSpan> elapsed, Func<TimeSpan, Task> wait)
    {
        ConnectResult? last = null;
        while (true)
        {
            var now = Read(game);
            if (now is not null && now == last) return now;
            // a gone process cannot be read: its last finished read is the result
            if (Exited(game)) return now ?? last;
            if (elapsed() >= Within) return null;
            last = now;
            await wait(elapsed() < FastFor ? FastEvery : Every);
        }
    }

    static bool Exited(GameProcess game)
    {
        try { return game.ExitCode() is not null; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or ObjectDisposedException) { return true; }
    }
}

/// <summary>The game's connect result (<see cref="GameConnect"/>): the HTTP status (0: no reply) and the Windows error code (0: none).</summary>
public sealed record ConnectResult(int Status, uint Error)
{
    /// <summary>The WinHTTP errors a failed connect ends with, by their code.</summary>
    static readonly Dictionary<uint, string> Names = new()
    {
        [12002] = "timeout", [12007] = "name not resolved", [12029] = "cannot connect", [12030] = "connection error", [12044] = "client certificate needed",
        [12152] = "invalid server response", [12175] = "secure failure", [12180] = "proxy detection failed",
    };

    /// <summary>As runs.json records it (<c>connect_error</c>): the code and its name when known (<c>12175 secure failure</c>); null without an error.</summary>
    public string? ErrorText => Error == 0 ? null : Names.TryGetValue(Error, out var name) ? $"{Error} {name}" : $"{Error}";

    /// <summary>As the log says it: <c>status 0, Windows error 12175 (secure failure)</c>, or <c>status 200</c>.</summary>
    public string Text => Error == 0 ? $"status {Status}" : Names.TryGetValue(Error, out var name) ? $"status {Status}, Windows error {Error} ({name})" : $"status {Status}, Windows error {Error}";
}

/// <summary>
/// The PC's settings the game's WinHTTP connect depends on and the launcher's own pre-flight does not (#1150), for a direct session that did not connect: whether a system WinHTTP proxy is set (its kind only, never its name or
/// bypass list), and WinHTTP's <c>DefaultSecureProtocols</c> in the 64-bit and the 32-bit registry view (the game is 32-bit and reads the latter).
/// </summary>
public static class WinHttpSetup
{
    /// <summary>For example <c>proxy none; DefaultSecureProtocols 64-bit 2720, 32-bit not set</c>. Never throws.</summary>
    public static string Describe()
    {
        int? access = null;
        if (WinHttpGetDefaultProxyConfiguration(out var info))
        {
            access = (int)info.AccessType;
            // the proxy's name and bypass list are freed unread
            GlobalFree(info.Proxy);
            GlobalFree(info.Bypass);
        }
        return Text(access, Protocols(RegistryView.Registry64), Protocols(RegistryView.Registry32));
    }

    /// <summary>The text of <see cref="Describe"/>: only the proxy's kind (1 none, 3 named, else its number) and two numbers.</summary>
    internal static string Text(int? access, int? protocols64, int? protocols32) =>
        $"proxy {access switch { null => "unknown", 1 => "none", 3 => "named", { } a => $"kind {a}" }}; DefaultSecureProtocols 64-bit {protocols64?.ToString() ?? "not set"}, 32-bit {protocols32?.ToString() ?? "not set"}";

    static int? Protocols(RegistryView view)
    {
        try
        {
            using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Internet Settings\WinHttp");
            return key?.GetValue("DefaultSecureProtocols") is int v ? v : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProxyInfo
    {
        public uint AccessType;
        public nint Proxy, Bypass;
    }

    [DllImport("winhttp.dll", SetLastError = true)] static extern bool WinHttpGetDefaultProxyConfiguration(out ProxyInfo info);
    [DllImport("kernel32.dll")] static extern nint GlobalFree(nint memory);
}
