using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>A challenge definition the server cannot read or evaluate never completes and never stops the others.</summary>
public class ChallengeEdgeTests : StateTestBase
{
    static JsonObject Def(long id, string conditions) => new()
    {
        ["id"] = id, ["update_message"] = $"Challenge {id} completed", ["objectives_hash"] = "h",
        ["objectives"] = new JsonArray(new JsonObject { ["event_type"] = "KILL", ["objective_data"] = new JsonObject { ["id"] = 1, ["conditions"] = conditions } }).ToJsonString(),
    };

    long[] Completed()
    {
        using var con = state.Store.Open(8);
        return [.. con.Rows("SELECT challenge_id FROM challenges WHERE account_id = $a ORDER BY challenge_id").Select(r => (long)r[0])];
    }

    [Fact]
    public void ADefinitionOfWordsTheParserOrTheEvaluatorRefusesIsLeftOutAndTheGoodOneStillCompletes()
    {
        var broken = new JsonObject { ["id"] = 900, ["update_message"] = "x", ["objectives_hash"] = "h", ["objectives"] = "{not json" };
        string[] bad =
        [
            "a.texture() == $",                // a character no token is
            "(a.texture() == 2",               // a bracket never closed
            "a.texture() == {1 2}",            // a list with no comma
            "a.range('minimum' 'x') == 0",     // call arguments with no comma
            "a.nothing() == 1",                // a call that does not exist
            "a.texture() == c.texture.MISSING",  // a constant no table has
            "a.texture() == 2 extra",          // words left over
        ];
        var list = new JsonArray([broken, .. bad.Select((c, i) => (JsonNode)Def(901 + i, c)),
            Def(950, "a.range() > 'far'"),  // reads, then compares a number with text: refused when evaluated
            Def(951, "a.texture() == c.texture.ALBINO")]);
        state = new State(Db, Py.DumpBytes(CONNECT), BASE, ICON, APP, LOCALE, TEXTURES, offline: false, challenges: list);
        state.CreateAccount(8, "player");
        state.HeartbeatReply(8, Events(O("""{"event": 7, "individual": 1, "species": 1, "gender": 0, "weight_grams": 50000, "texture": 2}"""), O("""{"event": 2, "individual": 1, "animal_state": 3}""")));
        Assert.Equal([951L], Completed());
    }
}
