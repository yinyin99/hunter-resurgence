using System.Text;
using static Resurgence.Launcher.LogLock;

namespace Resurgence.Launcher;

/// <summary>
/// The direct connection (#654, docs/launcher.md#direct-connection): the game has one host name built in for everything it sends and every page it loads, <c>game_web_host</c>.
/// At a direct start of the known exe (the one of <see cref="LogLock.Known"/>), while the game is suspended, the launcher writes the name the server announced (and an ending zero) into a page of the game's memory
/// and points the eight places of the game's code that use the built-in name at it: five that load its address into a register, and three that push its length and its address (they get the new length too).
/// Before anything is written every value is checked: the built-in name at its place, the bytes of each of the eight places, and the game's code section, which must hold the eight places' patterns (each opcode or push of the length with the name's address)
/// exactly at those eight places and at no other. The bare address is not counted: at a few of the bases Windows can load the game at, other bytes of the code happen to read as that address, which the patterns never match.
/// Then everything written is read back. Unlike the other patches a failure is not lenient: a game that would talk to the built-in name cannot play without the player kit, so the caller ends the game (it is never resumed patched in part).
/// Nothing on disk changes.
/// </summary>
/// <param name="ExeSha256">The SHA-256 of the exe this applies to (lowercase hex).</param>
/// <param name="Host">Offset from the image base of the built-in name.</param>
/// <param name="Code">Offset of the game's code section.</param>
/// <param name="CodeSize">Its size in bytes.</param>
/// <param name="Loads">The places that load the name's address into a register: the offset of each instruction and its opcode; the 4 bytes after the opcode are the address.</param>
/// <param name="Pushes">The places that push the name's length, then its address: the offset of each <c>push length</c> (2 bytes), the <c>push address</c> follows.</param>
public sealed record HostPatch(string ExeSha256, uint Host, uint Code, uint CodeSize, (uint At, byte Opcode)[] Loads, uint[] Pushes)
{
    /// <summary>The same exe as the log lock.</summary>
    public static readonly HostPatch Known = new(LogLock.Known.ExeSha256, Host: 10767744, Code: 4096, CodeSize: 9798756,
        Loads: [(407668, 186), (408981, 184), (1402015, 185), (1402045, 184), (1462746, 184)], Pushes: [6066406, 6066420, 6066457]);

    /// <summary>The longest name: the pushed length is a signed byte.</summary>
    public const int MaxLength = 127;

    /// <summary>A name the game can be pointed at: 1 to 127 characters of <c>a-z 0-9 . -</c> with a dot, without <c>dev</c> or <c>beta</c> (the game takes a host that holds either for a test server).</summary>
    public static bool Valid(string name) => name.Length is > 0 and <= MaxLength && name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-')
        && name.Contains('.') && !name.Contains("dev", StringComparison.Ordinal) && !name.Contains("beta", StringComparison.Ordinal);

    /// <summary>
    /// Checks every place, then writes <paramref name="name"/> into a new page, points the eight places at it and reads everything back. Null when applied, else why not; after a failure the game
    /// may be patched in part, so the caller must end it.
    /// </summary>
    /// <param name="canonical">The name the game has built in (<c>game_web_host</c> of settings.json): the text that must be at <see cref="Host"/>.</param>
    public string? Apply(ISuspendedGame game, string canonical, string name)
    {
        if (!Valid(name)) return "the announced name is not 1 to 127 characters of a-z 0-9 . - with a dot and without dev or beta";
        if (canonical.Length is 0 or > MaxLength || !Ascii.IsValid(canonical)) return "game_web_host is not a host name";
        var image = game.Image;
        if (image == 0) return "the game's memory could not be read";
        var built = D(image + Host);
        if (game.Read(image + Host, canonical.Length + 1) is not { } found || !found.AsSpan().SequenceEqual((byte[])[.. Encoding.ASCII.GetBytes(canonical), 0])) return "the game's built-in host name is not game_web_host";
        var sites = Sites(image, (byte)canonical.Length, built).ToList();
        for (var i = 0; i < sites.Count; i++)
            if (game.Read(sites[i].At, sites[i].Bytes.Length) is not { } bytes || !bytes.AsSpan().SequenceEqual(sites[i].Bytes)) return $"place {i + 1} holds other values";
        if (game.Read(image + Code, (int)CodeSize) is not { } code) return "the game's code could not be read";
        var uses = sites.Select(s => s.Bytes).DistinctBy(Convert.ToHexString).SelectMany(p => Find(code, p, image + Code)).Order().ToList();
        if (!uses.SequenceEqual(sites.Select(s => s.At).Order())) return $"the game's code uses the host name at {uses.Count} places, not at exactly the {sites.Count} known ones";

        byte[] text = [.. Encoding.ASCII.GetBytes(name), 0];
        var page = game.Allocate(text.Length);
        if (page == 0) return "no memory could be allocated in the game";
        var writes = Sites(image, (byte)name.Length, D(page)).Prepend((At: page, Bytes: text)).ToList();
        for (var i = 0; i < writes.Count; i++)
            if (!game.Write(writes[i].At, writes[i].Bytes)) return i == 0 ? "the name could not be written" : $"place {i} could not be written";
        for (var i = 0; i < writes.Count; i++)
            if (game.Read(writes[i].At, writes[i].Bytes.Length) is not { } back || !back.AsSpan().SequenceEqual(writes[i].Bytes)) return i == 0 ? "the name reads back otherwise" : $"place {i} reads back otherwise";
        return null;
    }

    /// <summary>The eight places with their bytes for a name of <paramref name="length"/> at the address <paramref name="address"/>: the loads, then the pushes (<c>push length; push address</c>).</summary>
    IEnumerable<(uint At, byte[] Bytes)> Sites(uint image, byte length, byte[] address) =>
        Loads.Select(l => (image + l.At, (byte[])[l.Opcode, .. address])).Concat(Pushes.Select(p => (image + p, (byte[])[106, length, 104, .. address])));
}
