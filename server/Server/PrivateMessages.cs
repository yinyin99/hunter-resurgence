// The inbox: the notice conversation and the restored conversations of players who are on the server (#1555), docs/server.md#messages.
using System.Text;
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>One conversation of the inbox: <see cref="Game"/> is its entry in `Chat/conversations`; <see cref="Partner"/> the notice sender's id, or the partner's account id
    /// (a restored partner who is a player here, as the account that holds their profile) or, on a local server, the restored one's own user id; <see cref="Archived"/> the saved user ids whose thread the backup held.</summary>
    sealed class Conv(long partner, JsonObject game, bool unread, List<long> archived)
    {
        public long Partner { get; } = partner;
        public JsonObject Game { get; } = game;
        public bool Unread { get; set; } = unread;
        public List<long> Archived { get; } = archived;
    }

    /// <summary>Who of the saved user ids is a player here now (`uid`: its account id and handle): an account with that id, else the account a zip of that user id was restored onto, else the account of a restored claim of that archived
    /// user id (<see cref="Store.Holder"/>); not a banned account and not the sample's. One query for the whole list.</summary>
    Dictionary<long, (long Account, string Handle)> HoldersOf(IEnumerable<long> uids)
    {
        using var con = Store.Open();
        return con.Rows("""
            SELECT u.value, a.id, a.handle FROM json_each(?1) u
            JOIN accounts a ON a.id = COALESCE(
                (SELECT id FROM accounts WHERE id = u.value),
                (SELECT account_id FROM restored_ids WHERE user_id = u.value),
                (SELECT account_id FROM claims WHERE archived_uid = u.value AND state = 'restored' ORDER BY id LIMIT 1))
            WHERE a.banned = 0 AND a.id IS NOT ?2
            """, "[" + string.Join(',', uids.Distinct()) + "]", LocalAccount).ToDictionary(r => (long)r[0], r => ((long)r[1], (string)r[2]));
    }

    /// <summary>The saved user ids that are <paramref name="player"/> now (<see cref="HoldersOf"/> of the ones that can be: its own, the ones restored onto it, the ones it claimed): what one conversation needs, in three lookups
    /// instead of one per saved conversation.</summary>
    Dictionary<long, (long Account, string Handle)> HoldersOfPlayer(long player)
    {
        List<long> uids;
        using (var con = Store.Open())
            uids = [.. con.Rows("SELECT ?1 UNION SELECT user_id FROM restored_ids WHERE account_id = ?1 UNION SELECT archived_uid FROM claims WHERE account_id = ?1 AND state = 'restored'", player).Select(r => (long)r[0])];
        return HoldersOf(uids).Where(h => h.Value.Account == player).ToDictionary(h => h.Key, h => h.Value);
    }

    /// <summary>The player's conversations: the notice sender's first (newest message as preview), then the others by time of their newest message. On a community server a restored conversation is listed only when
    /// its partner is a player here (<see cref="HoldersOf"/>) and not a `DeletedUser_` name; the others stay in the account's extras as saved and show again once their partner has an account (#1555). A restored
    /// partner is listed by the account's current user id and handle, one conversation. <paramref name="only"/>: the one player a caller reads the conversation of
    /// (-1: none), so the restored ones are not each looked up; the list has the notice conversation and that player's.</summary>
    List<Conv> Inbox(long account, long? only = null)
    {
        object[]? newest;
        long unread;
        List<JsonNode?> restored;
        using (var con = Con(account))
        {
            newest = con.Rows("SELECT content, ts FROM messages WHERE account_id = $a AND sender = ? ORDER BY id DESC LIMIT 1", SYSTEM_SENDER).FirstOrDefault();
            unread = (long)con.Scalar("SELECT COUNT(*) FROM messages WHERE account_id = $a AND read = 0")!;
            restored = PlayerRows.RestoredConversations(con);
        }
        var notice = new List<Conv>();
        if (newest is not null)
        {
            var thread = Sender();
            thread["read"] = unread == 0 ? 1 : 0;
            thread["ts"] = Py.FromSql(newest[1]);
            thread["preview"] = Py.FromSql(newest[0]);
            notice.Add(new(SYSTEM_SENDER, thread, unread > 0, []));
        }
        var uids = restored.Select(c => long.TryParse(Plain(c?["user_id"]), out var uid) ? uid : 0).ToList();
        var holders = !Online ? [] : only is { } one ? HoldersOfPlayer(one) : HoldersOf(uids);
        Dictionary<long, Conv> others = [];
        List<Conv> order = [];  // the restored ones in their saved order, then the new ones
        for (var i = 0; i < restored.Count; i++)
        {
            if (restored[i] is not JsonObject saved) continue;
            var partner = uids[i];
            (long Account, string Handle) holder = default;
            if (Online && (!holders.TryGetValue(partner, out holder) || Plain(saved["handle"]).StartsWith("DeletedUser_", StringComparison.OrdinalIgnoreCase))) continue;  // hidden ones are not copied
            var game = (JsonObject)saved.DeepClone();
            if (Online) (partner, game["user_id"], game["handle"]) = (holder.Account, holder.Account, holder.Handle);
            if (others.TryGetValue(partner, out var twin))  // two saved user ids of one player: the newer entry, both threads
            {
                twin.Archived.Add(uids[i]);
                if (Time(game["ts"]) > Time(twin.Game["ts"])) foreach (var key in new[] { "ts", "preview", "read" }) twin.Game[key] = game[key]?.DeepClone();
            }
            else order.Add(others[partner] = new(partner, game, false, [uids[i]]));
        }
        return [.. notice, .. order.OrderByDescending(c => Time(c.Game["ts"]))];
    }

    JsonObject EmptyThread() => new() { ["total"] = 0, ["messages"] = new JsonArray() };

    /// <summary>The thread with a user id, newest first, as `{total, messages}`: the notice sender's
    /// (reading it marks it read); else that partner's: the thread the backup held as saved (reading marks nothing). A user id that is none of the
    /// conversations of <see cref="Inbox"/> has an empty thread. <paramref name="known"/>: the conversation, when the caller has it already.</summary>
    JsonObject ThreadOf(long account, string userId, bool markRead, Conv? known = null)
    {
        var sender = long.TryParse(userId, out var parsed) && Py.IsDigit(userId) ? parsed : -1;
        if (sender == SYSTEM_SENDER)
        {
            List<object[]> rows;
            using (var con = Con(account))
            {
                con.Begin();
                rows = con.Rows("SELECT content, ts FROM messages WHERE account_id = $a AND sender = ? ORDER BY id DESC", SYSTEM_SENDER);
                if (markRead) con.Exec("UPDATE messages SET read = 1 WHERE account_id = $a AND sender = ?", SYSTEM_SENDER);
                con.Commit();
            }
            return new JsonObject
            {
                ["total"] = rows.Count,
                ["messages"] = new JsonArray(rows.Select(r =>
                {
                    var m = Sender();
                    m["content"] = Py.FromSql(r[0]);
                    m["ts"] = Py.FromSql(r[1]);
                    return (JsonNode?)m;
                }).ToArray()),
            };
        }
        if ((known ?? Inbox(account, sender).FirstOrDefault(c => c.Partner == sender)) is not { } conv) return EmptyThread();
        List<JsonNode?> messages = [];
        JsonObject? only = null;  // a single saved thread and nothing said here: as saved
        using (var con = Con(account))
            foreach (var uid in conv.Archived)
                if (PlayerRows.RestoredThread(con, uid.ToString()) is JsonObject saved)
                {
                    only = only is null && messages.Count == 0 ? saved : null;
                    foreach (var m in saved["messages"] as JsonArray ?? [])
                    {
                        if (m is JsonObject kept && uid != sender && Plain(kept["user_id"]) == uid.ToString()) kept["user_id"] = sender;  // the partner's own messages: by the account that holds their profile now
                        messages.Add(m?.DeepClone());
                    }
                }
        if (only is not null) return only;
        var all = new JsonArray([.. messages.OrderByDescending(m => Time(m?["ts"]))]);
        return new JsonObject { ["total"] = all.Count, ["messages"] = all };
    }

    /// <summary>Chat/conversation user_id=&lt;id&gt;: the thread, newest first.</summary>
    public byte[] ConversationReply(long account, byte[] formBody) =>
        Py.DumpBytes(ThreadOf(account, Form1(Py.ParseQs(Encoding.UTF8.GetString(formBody)), "user_id"), true));
}
