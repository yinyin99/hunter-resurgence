using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>#975 over HTTP, as the website and the game read it: a clue of the mission's species in another reserve ticks nothing on the website's missions page nor in the game's mission reply, one in the mission's reserve ticks it.</summary>
public class MissionReserveWebTests : MissionTestBase
{
    static readonly JsonObject Cfg = new(Replay.HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));

    // mission 1 lists reserve 2; its second objective keeps it active, so the page shows the first one's tick
    const string Missions = """
        {"missions": [{"id": 1, "title": "One Reserve", "dependencies": [], "rewards": [{"text": "10 gm$"}], "reserves": [2],
          "objectives": [{"id": 0, "title": "At any point during the same hunt, ID any clue from a Test Deer"}, {"id": 1, "title": "Harvest a Test Fox"}]}]}
        """;

    [Fact]
    public async Task TestAClueInAnotherReserveTicksNothingOnThePageOrInTheGamesReplyAndOneInItsOwnDoes()
    {
        state = New("web-reserve.db", Missions);
        await using var server = await Loopback.StartAsync(new Replay.Game(new Replay.HarTable(), Cfg, state, tmp), tmp);
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={state.Store.CreateWebSession(ME, TimeSpan.FromHours(1))}");
        var token = state.Store.CreateToken(ME);
        Assert.Equal(200, (await server.SendAsync("POST", "web.test", "/account/missions/activate", [cookie, ("X-Requested-With", "x"), ("Content-Type", "application/x-www-form-urlencoded")], Encoding.ASCII.GetBytes("mission_id=1"))).Status);

        async Task<(string State, string Done, string GameObjectives)> Read()
        {
            var page = JsonNode.Parse((await server.SendAsync("GET", "web.test", "/account/missions", [cookie])).Body)!["missions"]!.AsArray().Single(m => (long)m!["id"]! == 1)!;
            var game = await server.SendAsync("POST", "api.test", Replay.MISSIONS, [("Content-Type", "application/x-www-form-urlencoded")], Encoding.ASCII.GetBytes("oauth_access_token=" + token));
            var reply = JsonNode.Parse(game.Body)!;
            return ((string)page["state"]!, string.Join(",", page["objectives_done"]!.AsArray().Select(d => (bool)d!)), reply["states"]!["1"]!["objectives"]!.ToJsonString());
        }

        Launch(3);
        Hb(Clue(1, 2));  // a deer's footprints in reserve 3: the mission lists reserve 2 only
        Assert.Equal(("active", "False,False", "[]"), await Read());
        Launch(2);
        Hb(Clue(2, 2));  // the same clue in reserve 2
        Assert.Equal(("active", "True,False", "[0]"), await Read());
    }
}
