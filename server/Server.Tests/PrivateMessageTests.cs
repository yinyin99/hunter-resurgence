using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Replay;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The inbox of a community server through the real HTTP pipeline (the website's `/account/messages` routes) and the game's own replies: the restored conversations whose partner is not a player here (#1555).</summary>
public class PrivateMessageTests : StateTestBase, IAsyncLifetime
{
    static readonly JsonObject Cfg = new(HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));
    const long Me = 100, Bob = 101;
    Loopback server = null!;
    readonly Dictionary<long, string> cookies = [];
    double now = 1_800_000_000;

    public async ValueTask InitializeAsync() => await StartAsync(offline: false);

    protected override ValueTask StopServersAsync() => server.DisposeAsync();

    async Task StartAsync(bool offline)
    {
        if (server is not null) await server.DisposeAsync();
        state = new State(Db, Py.DumpBytes(Fixtures.CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: offline) { Clock = () => now };
        server = await Loopback.StartAsync(new Game(Cfg, state, tmp), tmp);
        cookies.Clear();
        if (!offline)
            foreach (var (id, handle) in new[] { (Me, "Me_Hunter"), (Bob, "Bob") }) state.CreateAccount(id, handle);
    }

    (string, string) Cookie(long account) => ("Cookie", "hr_session=" + (cookies.TryGetValue(account, out var c) ? c : cookies[account] = state.Store.CreateWebSession(account, TimeSpan.FromHours(1))));

    Task<Reply> Get(long account, string path) => server.SendAsync("GET", "web.test", path, [Cookie(account)]);

    Task<Reply> Post(long account, string path, string form) =>
        server.SendAsync("POST", "web.test", path, [("Content-Type", "application/x-www-form-urlencoded"), ("X-Requested-With", "XMLHttpRequest"), Cookie(account)], Encoding.UTF8.GetBytes(form));

    static JsonNode Body(Reply r) => JsonNode.Parse(r.Body)!;

    async Task<JsonArray> Conversations(long account) => Body(await Get(account, "/account/messages"))["conversations"]!.AsArray();

    static string Handles(JsonArray list) => string.Join(',', list.Select(c => (string)c!["handle"]!));

    // ---- #1555: restored conversations whose partner is not on the server

    const string Saved = """
        [{"handle": "Alive", "user_id": 201, "read": 0, "ts": 1700000500, "preview": "own account"},
         {"handle": "OldName", "user_id": 600, "read": 1, "ts": 1700000400, "preview": "claimed by another account id"},
         {"handle": "Unclaimed", "user_id": 602, "read": 1, "ts": 1700000300, "preview": "nobody came back"},
         {"handle": "DeletedUser_603", "user_id": 603, "read": 1, "ts": 1700000200, "preview": "deleted"}]
        """;

    void RestoreInbox()
    {
        state.CreateAccount(201, "Alive");
        state.CreateAccount(300, "NewName");
        using var shared = state.Store.Open();
        shared.Exec("INSERT INTO claims (account_id, archived_uid, handle, hunterscore, state, ts, note, keep_handle) VALUES (300, 600, 'OldName', 0, 'restored', 1, '', 0)");  // the profile of user id 600 is the account 300's
        using var con = state.Store.Open(Me);
        PlayerRows.SetExtra(con, "Chat_conversations.json", JsonNode.Parse(Saved));
        PlayerRows.SetExtra(con, "Chat_conversation__user_id=201.json", O("""{"total": 1, "messages": [{"handle": "Alive", "user_id": 201, "content": "hello from Alive", "ts": 1700000500}]}"""));
        PlayerRows.SetExtra(con, "Chat_conversation__user_id=600.json", O("""{"total": 2, "messages": [{"handle": "OldName", "user_id": 600, "content": "from the old id", "ts": 1700000400}, {"handle": "Me", "user_id": 7, "content": "mine", "ts": 1700000390}]}"""));
        PlayerRows.SetExtra(con, "Chat_conversation__user_id=602.json", O("""{"total": 1, "messages": [{"handle": "Unclaimed", "user_id": 602, "content": "nobody reads it", "ts": 1700000300}]}"""));
        PlayerRows.SetExtra(con, "Chat_conversation__user_id=603.json", O("""{"total": 1, "messages": [{"handle": "DeletedUser_603", "user_id": 603, "content": "gone", "ts": 1700000200}]}"""));
        con.Exec("INSERT INTO messages (account_id, sender, content, ts) VALUES ($a, ?, 'welcome', 1)", State.SYSTEM_SENDER);
    }

    [Fact]
    public async Task TestOnlyConversationsWithAPlayerOfTheServerAreListedOnBothRoutesAndTheOthersAre404()
    {
        RestoreInbox();
        // the website: the notice thread, the partner who has an account, the one whose profile account 300 holds (by its current name); not the unclaimed one nor DeletedUser_
        Assert.Equal("Server,Alive,NewName", Handles(await Conversations(Me)));
        // the game: the same conversations, the claimed one under the account's user id
        var game = Reply(state.ConversationsReply(Me)).AsArray();
        Eq("""[["Server", 1024], ["Alive", 201], ["NewName", 300]]""", new JsonArray([.. game.Select(c => (JsonNode?)T(c!["handle"], c["user_id"]))]));

        Assert.Equal(200, (await Get(Me, "/account/messages/thread?handle=Server")).Status);
        Eq("""{"messages": [{"mine": false, "content": "hello from Alive", "ts": 1700000500}]}""", Body(await Get(Me, "/account/messages/thread?handle=alive")));
        // the claimed partner's messages are theirs under the account's id, whatever id the backup saved them under
        Eq("""{"messages": [{"mine": false, "content": "from the old id", "ts": 1700000400}, {"mine": true, "content": "mine", "ts": 1700000390}]}""", Body(await Get(Me, "/account/messages/thread?handle=NewName")));
        foreach (var hidden in new[] { "Unclaimed", "DeletedUser_603", "OldName" })  // the saved name of a claimed partner is not theirs any more
        {
            Assert.Equal(404, (await Get(Me, $"/account/messages/thread?handle={hidden}")).Status);
            Assert.Equal(404, (await Post(Me, "/account/messages/read", $"handle={hidden}")).Status);
        }
        Eq("""{"total": 0, "messages": []}""", Reply(state.ConversationReply(Me, "user_id=602"u8.ToArray())));
        Eq("""{"total": 0, "messages": []}""", Reply(state.ConversationReply(Me, "user_id=603"u8.ToArray())));
        Eq("2", Reply(state.ConversationReply(Me, "user_id=300"u8.ToArray()))["total"]);
        Assert.Equal(1, state.Unread(Me));  // only the notice thread counts as unread, as before
    }

    [Fact]
    public async Task TestAHiddenConversationIsKeptAndShowsAgainOnceItsPartnerClaimsTheProfile()
    {
        RestoreInbox();
        Assert.Equal("Server,Alive,NewName", Handles(await Conversations(Me)));
        string Saved1()
        {
            using var con = state.Store.Open(Me);
            return (string)con.Scalar("SELECT body FROM extras WHERE account_id = $a AND path = 'Chat_conversations.json'")!;
        }
        var before = Saved1();

        state.CreateAccount(400, "Latecomer");
        using (var shared = state.Store.Open()) shared.Exec("INSERT INTO claims (account_id, archived_uid, handle, hunterscore, state, ts, note, keep_handle) VALUES (400, 602, 'Unclaimed', 0, 'waiting', 1, '', 0)");
        Assert.Equal("Server,Alive,NewName", Handles(await Conversations(Me)));  // a claim waiting for the operator is no player yet
        using (var shared = state.Store.Open()) shared.Exec("UPDATE claims SET state = 'restored' WHERE account_id = 400");

        Assert.Equal("Server,Alive,NewName,Latecomer", Handles(await Conversations(Me)));
        Eq("""{"messages": [{"mine": false, "content": "nobody reads it", "ts": 1700000300}]}""", Body(await Get(Me, "/account/messages/thread?handle=Latecomer")));
        Assert.Equal(404, (await Get(Me, "/account/messages/thread?handle=Unclaimed")).Status);
        Assert.Equal(before, Saved1());  // hidden, never deleted: the saved list is as it was
        Assert.Equal("[]", Encoding.ASCII.GetString(state.ConversationsReply(Bob)));  // another account sees none of them
    }

    [Fact]
    public async Task TestALocalServerListsTheRestoredConversationsAsSaved()
    {
        await StartAsync(offline: true);
        var me = state.LocalAccount;
        using (var con = state.Store.Open(me)) PlayerRows.SetExtra(con, "Chat_conversations.json", JsonNode.Parse(Saved));
        Eq("""["Alive", "OldName", "Unclaimed", "DeletedUser_603"]""", new JsonArray([.. Reply(state.ConversationsReply(me)).AsArray().Select(c => c!["handle"]!.DeepClone())]));
    }
}
