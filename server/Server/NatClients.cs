// The punch-through server's list of connected clients (docs/server.md#multiplayer): its snapshot file, one line "guid ip port unix-time" per client, which the server reads to learn the IPv4 address of a
// host whose connect came over IPv6. Never an error: a missing, unreadable, partial or malformed file just knows nobody.
using System.Net;
using System.Net.Sockets;

namespace Resurgence.Server;

public sealed class NatClients(string path)
{
    readonly object gate = new();
    (DateTime Written, long Length)? read;
    Dictionary<string, string> table = [];

    /// <summary>The server's line at its start, and the list when the `natpt_clients_file` setting names one (<paramref name="path"/> null: off).</summary>
    public static (NatClients? Clients, string Message) Open(string? path) =>
        path is null ? (null, "punch-through addresses: off (no natpt_clients_file)") : (new NatClients(path), "punch-through addresses: from " + Path.GetFileName(path));

    /// <summary>The IPv4 address the punch-through server has for the network id `guid` (decimal text), null when it has none. The file is read again when its write time or length changed (once per call at most: a stat).</summary>
    public string? Ipv4Of(string guid)
    {
        lock (gate)
        {
            try
            {
                var info = new FileInfo(path);
                var stamp = info.Exists ? (info.LastWriteTimeUtc, info.Length) : ((DateTime, long)?)null;
                if (stamp != read)
                {
                    table = stamp is null ? [] : Parse(File.ReadAllText(path));
                    read = stamp;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                table = [];
                read = null;  // read again next time: the writer may have been replacing the file
            }
            return table.GetValueOrDefault(guid);
        }
    }

    /// <summary>The lines that are whole (end in a newline) and well formed (`guid` digits, a dotted-quad IPv4 address, a port, a time); later lines win.</summary>
    static Dictionary<string, string> Parse(string text)
    {
        var map = new Dictionary<string, string>();
        foreach (var line in text[..(text.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries))
            if (line.Split(' ') is [var id, var ip, var port, var time] && ulong.TryParse(id, out var guid) && ushort.TryParse(port, out _) && long.TryParse(time, out _)
                && ip.Count(c => c == '.') == 3 && IPAddress.TryParse(ip, out var address) && address.AddressFamily == AddressFamily.InterNetwork)
                map[guid.ToString()] = ip;
        return map;
    }
}
