using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The console lines that say what set the equipped slots (#932): the loadout a launch put on, and the other writes with their source.</summary>
[Collection("ProcessState")]  // the tests capture the console
public class LoadoutWriteLogTests : StateTestBase
{
    const long OWNER = 8;

    public LoadoutWriteLogTests()
    {
        state = new(Db, Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false);
        state.CreateAccount(OWNER, "owner");
        using var con = state.Store.Open(OWNER);
        con.Begin();
        foreach (var (guid, item, slot) in new[] { (301, 5, 3), (302, 5, 0), (303, 2, 5), (306, 610, 23) })
            PlayerRows.AddItem(con, guid, item, slot, null, new JsonObject());
        con.Exec("INSERT INTO loadouts (account_id, name, color, entries) VALUES ($a, 'Mine', 0, ?)",
                 """[{"slot_id": 2, "item_id": 5}, {"slot_id": 5, "item_id": 2}, {"slot_id": 3, "item_id": 5}]""");
        con.Commit();
    }

    long LoadoutId()
    {
        using var con = state.Store.Open(OWNER);
        return Convert.ToInt64(con.Scalar("SELECT id FROM loadouts WHERE account_id = $a"));
    }

    /// <summary>The console lines `act` writes.</summary>
    static List<string> Console_(Action act)
    {
        var (old, output) = (Console.Out, new StringWriter());
        Console.SetOut(output);
        try { act(); }
        finally { Console.SetOut(old); }
        return [.. output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'))];
    }

    [Fact]
    public void TestALaunchSaysWhichLoadoutItPutOn()
    {
        var id = LoadoutId();
        var lines = Console_(() => state.NoteLaunch(OWNER, Encoding.ASCII.GetBytes($"start=100&reserve=2&loadout_id={id}")));
        Assert.Contains($"loadout applied at start: account {OWNER} loadout {id} items 3", lines);
    }

    [Theory]
    [InlineData("loadout_id=0")]
    [InlineData("loadout_id=abc")]
    [InlineData("loadout_id=99999")]  // not the account's
    [InlineData("")]
    public void TestALaunchWithNoLoadoutSaysNone(string form)
    {
        var lines = Console_(() => state.NoteLaunch(OWNER, Encoding.ASCII.GetBytes("start=100&reserve=2&" + form)));
        Assert.Contains($"loadout applied at start: account {OWNER} loadout none items 3", lines);  // the start kit's item in slot 1, the rifle and the scope that were already equipped; the placed item is not equipped
    }

    [Fact]
    public void TestTheInventoryPagesSaveSaysItsSourceAndTheCount()
    {
        var form = Encoding.ASCII.GetBytes("mapping=" + Uri.EscapeDataString("""[{"item_guid": 302, "slot_id": 4}]"""));
        var lines = Console_(() => state.MoveMultiple2Reply(OWNER, form));
        Assert.Equal([$"equipped set changed: account {OWNER} source inventory-save items 4"], lines);
    }

    [Fact]
    public void TestAMoveFromTheGameSaysItsSourceAndAPlacementDoesNot()
    {
        var lines = Console_(() => state.HeartbeatReply(OWNER, """{"events": [{"event": 8, "item": 302, "slot": 4}]}"""u8.ToArray()));
        Assert.Contains($"equipped set changed: account {OWNER} source move items 4", lines);
        lines = Console_(() => state.HeartbeatReply(OWNER, """{"events": [{"event": 8, "item": 306, "slot": 0}]}"""u8.ToArray()));
        Assert.DoesNotContain(lines, l => l.StartsWith("equipped set changed"));
    }
}
