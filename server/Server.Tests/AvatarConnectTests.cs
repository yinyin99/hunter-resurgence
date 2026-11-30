using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The `avatar_url` of the connect reply is what the game sends to the other players of a hunt, and their Teams page draws the picture from it (#1162): on a community server it is the website's
/// copy, a link every PC reaches, not the game host's: a player on the hosts file sends a link on the game host, which a viewer on direct mode cannot reach (he saw an empty square). Invented list: 1000000 and 1000002.</summary>
public class AvatarConnectTests : StateTestBase
{
    const string Site = "https://site.test";

    State Make(string? site) => state = new State(Db, Py.DumpBytes(Fixtures.CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false,
        avatars: (JsonArray)JsonNode.Parse("""[{"id": 1000000, "url": "https://avatar.test/256/1000000.png"}, {"id": 1000002, "url": "https://avatar.test/256/1000002.png"}]""")!)
    { AvatarSite = site };

    string Sent(long account) => (string)Reply(state.ConnectReply(account))["account"]!["avatar_url"]!;

    void Import(long account) =>
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Db)!, "photos", account.ToString())).FullName, State.ImportedAvatar), [1]);

    [Fact]
    public void TheImportedPictureAndAListedOneAreTheWebsitesCopiesAndTheStoredLinkStays()
    {
        Make(Site);
        state.CreateAccount(50, "a");
        state.CreateAccount(51, "b");
        Import(50);
        Assert.True(state.SetAvatar(50, null));
        Assert.True(state.SetAvatar(51, 1000002));
        Assert.Equal($"{Site}/photos/50/{State.ImportedAvatar}", Sent(50));
        Assert.Equal($"{Site}/images/avatars/256/1000002.png", Sent(51));
        Assert.Equal($"{BASE}/photos/50/{State.ImportedAvatar}", (string)state.Store.AccountJson(50)["avatar_url"]!);  // stored on the game host: the rewrite and the migrations keep reading it
    }

    [Fact]
    public void AnImportedPictureThatIsGoneKeepsTheStoredLinkAndWithoutASiteNothingChanges()
    {
        Make(Site);
        state.CreateAccount(50, "a");
        Import(50);
        Assert.True(state.SetAvatar(50, null));
        File.Delete(Path.Combine(Path.GetDirectoryName(Db)!, "photos", "50", State.ImportedAvatar));
        Assert.Equal($"{BASE}/photos/50/{State.ImportedAvatar}", Sent(50));
        Make(null);
        state.CreateAccount(51, "b");
        Assert.True(state.SetAvatar(51, 1000002));
        Assert.Equal($"{BASE}/media/avatar/256/1000002.png", Sent(51));
    }
}
