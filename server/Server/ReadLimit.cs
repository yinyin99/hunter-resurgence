// Per-account caps on the reads that could walk the players: profile and hunt reads (ReadAllowed), pictures (PictureAllowed: one gallery page loads
// a picture per tile, so they have their own, larger cap), the friend search (SearchAllowed) and the rename checks (RenameAllowed).
namespace Resurgence.Server;

public sealed partial class State
{
    public const int ReadsPerMinute = 120, PicturesPerMinute = 600, SearchesPerHour = 30, RenamesPerHour = 60;

    /// <summary>The most messages one player sends in <see cref="MessageWindowSeconds"/> (#1545).</summary>
    public const int MessagesPerWindow = 30, MessageWindowSeconds = 600;

    /// <summary>Called with the account and the cap it hit (like `60 renames an hour`) when it keeps hitting caps (at most once an hour per account, whichever cap): the server alerts the review channel.</summary>
    public Action<long, string>? ReadAlert { get; set; }

    // ponytail: in memory, so a restart forgets the counts; one queue of times per account and cap, pruned as it is read
    enum Cap { Read, Picture, Search, Rename, Shot, Message }
    readonly Dictionary<(long Account, Cap Cap), Queue<double>> readTimes = [];
    readonly Dictionary<long, double> readAlerted = [];

    /// <summary>Count one profile or hunt read of the account: false, nothing counted, past <see cref="ReadsPerMinute"/> in the last minute
    /// (the route answers 429 `rate_limited`, or the game's empty reply).</summary>
    public bool ReadAllowed(long account) => Take(account, Cap.Read, ReadsPerMinute, 60) || Refused(account, $"{ReadsPerMinute} profile or hunt reads a minute");

    /// <summary>Count one read of another player's picture: false, nothing counted, past <see cref="PicturesPerMinute"/> in the last minute.</summary>
    public bool PictureAllowed(long account) => Take(account, Cap.Picture, PicturesPerMinute, 60) || Refused(account, $"{PicturesPerMinute} pictures a minute");

    /// <summary>Count one friend search of the account: false, nothing counted, past <see cref="SearchesPerHour"/> in the last hour.</summary>
    public bool SearchAllowed(long account) => Take(account, Cap.Search, SearchesPerHour, 3600) || Refused(account, $"{SearchesPerHour} friend searches an hour");

    /// <summary>Count one rename or check of a name of the account (`POST /account/rename`, #1268; the page checks as the player types): false, nothing counted, past <see cref="RenamesPerHour"/> in the last hour. A probe of names is what it stops.</summary>
    public bool RenameAllowed(long account) => Take(account, Cap.Rename, RenamesPerHour, 3600) || Refused(account, $"{RenamesPerHour} renames an hour");

    /// <summary>Count one message try of the account (`POST /account/messages/send`): false, nothing counted, past <see cref="MessagesPerWindow"/> in <see cref="MessageWindowSeconds"/> seconds.</summary>
    public bool MessageAllowed(long account) => Take(account, Cap.Message, MessagesPerWindow, MessageWindowSeconds) || Refused(account, $"{MessagesPerWindow} messages in {MessageWindowSeconds / 60} minutes");

    /// <summary>Whether <see cref="Take"/> would count one more now; nothing is counted.</summary>
    bool Room(long account, Cap cap, int max, double seconds)
    {
        lock (readTimes)
        {
            var now = Clock();
            if (!readTimes.TryGetValue((account, cap), out var times)) return true;
            while (times.Count > 0 && now - times.Peek() >= seconds) times.Dequeue();
            return times.Count < max;
        }
    }

    bool Take(long account, Cap cap, int max, double seconds)
    {
        lock (readTimes)
        {
            var now = Clock();
            if (!readTimes.TryGetValue((account, cap), out var times))
                readTimes[(account, cap)] = times = new();
            while (times.Count > 0 && now - times.Peek() >= seconds) times.Dequeue();
            if (times.Count >= max) return false;
            times.Enqueue(now);
            return true;
        }
    }

    /// <summary>A refusal: raises <see cref="ReadAlert"/> for the account and the cap's `limit` at most once an hour; always false.</summary>
    bool Refused(long account, string limit)
    {
        lock (readTimes)
        {
            var now = Clock();
            if (readAlerted.TryGetValue(account, out var at) && now - at < 3600) return false;
            readAlerted[account] = now;
        }
        ReadAlert?.Invoke(account, limit);
        return false;
    }
}
