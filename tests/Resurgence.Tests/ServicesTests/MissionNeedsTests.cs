using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Services;

namespace Resurgence.Tests.ServicesTests;

/// <summary>What the player owns decides which regular missions are doable and which purchase unlocks the most (<see cref="MissionNeeds"/>), and the server's lists are read as they come (<see cref="ServerMissionItemsService"/>).
/// Invented: a rifle in two finishes (1, 2), a bow (3), a round (4, unlimited when said), a scope (5) and a hidden-from-sale rifle finish (6).</summary>
public class MissionNeedsTests
{
    static NeedItem Item(int id, string name, string variant, string kind, long gms, bool buyable = true, bool unlimited = false) => new(id, name, variant, kind, gms / 17, gms, buyable, unlimited);

    static NeedObjective Obj(int id, params (string Kind, int[] Ids)[] needs) => new(id, $"Objective {id}", [.. needs.Select(n => new Need(n.Kind, n.Ids))]);

    static MissionNeeds Make(bool unlimitedRound = false) => new(
    [
        new(10, "A", 100, 0, [Obj(0, ("weapon", [1, 2]))]),                                       // the rifle, any finish
        new(11, "B", 300, 0, [Obj(0, ("weapon", [1, 2]), ("ammo", [4]))]),                      // rifle and round
        new(12, "C", 50, 0, [Obj(0, ("weapon", [3])), Obj(1, ("sight", [5]))]),                 // bow, and a scope in another objective
        new(13, "D", 20, 0, [Obj(0, ("weapon", [6]))]),                                            // a finish that is not sold
    ],
    [
        Item(1, "Test Rifle", "Wood", "weapon", 340), Item(2, "Test Rifle", "Camo", "weapon", 510), Item(3, "Test Bow", "", "weapon", 170), Item(4, "Test Round", "", "ammo", 17, unlimited: unlimitedRound),
        Item(5, "Test Scope", "", "sight", 85), Item(6, "Test Pistol", "Gold", "weapon", 0, buyable: false),
    ]);

    static HashSet<int> Own(params int[] ids) => [.. ids];

    [Fact]
    public void TheFinishesOfOneNameAreOneItemWithTheLowestPriceOfThoseSold()
    {
        var data = Make();
        Assert.Equal(["Test Bow", "Test Pistol", "Test Rifle", "Test Round", "Test Scope"], data.Groups.Select(g => g.Name));
        var rifle = data.Groups.Single(g => g.Name == "Test Rifle");
        Assert.Equal((340L, 20L), (rifle.Gms, rifle.Ems));
        Assert.False(data.Groups.Single(g => g.Name == "Test Pistol").Buyable);  // not sold: no price
        Assert.Equal(["A", "B"], data.MissionsOf(rifle).Select(m => m.Title));
        Assert.Equal(2, data.ObjectiveCount(rifle));
        Assert.Equal(["Test Rifle", "Test Round"], data.GroupsOf(data.Missions[1]).Select(g => g.Name));
    }

    [Fact]
    public void AMissionIsDoableWhenEveryNeedOfEveryObjectiveHasAnOwnedItem()
    {
        var data = Make();
        Assert.Empty(data.DoableNow(Own()));
        Assert.Equal(["A"], data.DoableNow(Own(2)).Select(m => m.Title));  // either finish
        Assert.Equal(["A", "B"], data.DoableNow(Own(1, 4)).Select(m => m.Title));
        Assert.Equal(["C"], data.DoableNow(Own(3, 5)).Select(m => m.Title));  // the bow alone is not enough for C
        Assert.Equal(["A", "B"], Make(unlimitedRound: true).DoableNow(Own(1)).Select(m => m.Title));  // an unlimited ammunition is everyone's
        Assert.Equal(["B"], data.DoableNow(Own(1, 4), Own(10)).Select(m => m.Title));  // completed missions are left out
    }

    [Fact]
    public void TheBestPurchaseUnlocksTheMostMissionsThenPaysTheMostThenCostsTheLeast()
    {
        var data = Make();
        // nothing owned: a rifle finish unlocks A (100 gm$), the bow and the scope alone unlock nothing, B needs the round too, D's pistol is not sold
        var best = data.Best(Own());
        Assert.Equal([("Test Rifle", "Wood", 1, 100L)], best.Select(p => (p.Item.Name, p.Item.Variant, p.Unlocks.Count, p.Gms)));  // the cheaper finish of the same name
        // with the rifle owned the round unlocks B; with the bow owned the scope unlocks C
        Assert.Equal([("Test Round", 1, 300L)], data.Best(Own(1)).Select(p => (p.Item.Name, p.Unlocks.Count, p.Gms)));
        Assert.Equal([("Test Rifle", 1, 100L), ("Test Scope", 1, 50L)], data.Best(Own(3)).Select(p => (p.Item.Name, p.Unlocks.Count, p.Gms)));  // both unlock one mission: the one that pays more is first
        Assert.Equal(["Test Round"], data.Best(Own(1), Own(10)).Select(p => p.Item.Name));  // a completed mission counts for nothing: B still counts
        Assert.Empty(data.Best(Own(1), Own(11)));  // B was done
    }

    [Fact]
    public void TheMostMissionsBeatTheMostGmAndAnOwnedNameIsNotOffered()
    {
        var both = new MissionNeeds(
            [new(1, "One", 10, 0, [Obj(0, ("weapon", [1]))]), new(2, "Two", 10, 0, [Obj(0, ("weapon", [1]))]), new(3, "Three", 500, 0, [Obj(0, ("weapon", [2]))])],
            [Item(1, "Test Rifle", "", "weapon", 170), Item(2, "Test Bow", "", "weapon", 17)]);
        Assert.Equal(["Test Rifle", "Test Bow"], both.Best(Own()).Select(p => p.Item.Name));  // two missions of 20 gm$ in all before one of 500
        Assert.Equal(["Test Bow"], both.Best(Own(1)).Select(p => p.Item.Name));
    }

    sealed class Answer(string body, HttpStatusCode code = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    static ServerMissionItemsService Service(Answer answer, string? cookie = "abc") =>
        new(new HttpClient(answer) { BaseAddress = new Uri("http://server.test") }, new ServerCookie { Value = cookie }, NullLogger<ServerMissionItemsService>.Instance);

    [Fact]
    public async Task TheMissionsAndItemsAreTheServersInThePlayersLanguage()
    {
        var answer = new Answer("""
            {"missions": [{"id": 3, "title": "Test", "gms": 100, "ems": 2, "objectives": [{"id": 0, "title": "Harvest", "needs": [{"kind": "weapon", "ids": [1, 2]}]}]}],
             "items": [{"id": 1, "name": "Test Rifle", "variant": "Wood", "kind": "weapon", "ems": 20, "gms": 340, "buyable": true, "unlimited": false}]}
            """);
        using var culture = new CultureScope("de");
        var data = await Service(answer).ItemsAsync();
        Assert.Equal(["/catalog/mission-items?lang=de"], answer.Paths);
        var mission = Assert.Single(data!.Missions);
        Assert.Equal((3, "Test", 100L, 2L), (mission.Id, mission.Title, mission.Gms, mission.Ems));
        Assert.Equal([1, 2], mission.Objectives.Single().Needs.Single().Ids);
        Assert.Equal("Test Rifle", Assert.Single(data.Groups).Name);
    }

    [Fact]
    public async Task ThePermittedAmmunitionHasTheEventsListsOnlyWhileTheServerSendsThem()
    {
        var running = new Answer("""
            {"ammo": [{"id": 4, "name": "Test Round", "variant": ""}], "species": [{"id": 1, "name": "Test Deer", "ammo": [4]}], "event": {"name": "season", "title": "Season", "species": [{"id": 1, "name": "Test Deer", "ammo": []}]}}
            """);
        var data = await Service(running).AmmoAsync();
        Assert.Equal(["/catalog/permitted-ammo"], running.Paths);
        Assert.Equal([4], data!.Species.Single().Ammo);
        Assert.Equal("Season", data.EventTitle);
        Assert.Empty(data.Event!.Single().Ammo);
        Assert.Null((await Service(new Answer("""{"ammo": [], "species": [], "event": null}""")).AmmoAsync())!.Event);
    }

    [Fact]
    public async Task NothingIsShownWithoutASessionOrAnAnswer()
    {
        var none = new Answer("{}");
        Assert.Null(await Service(none, cookie: null).ItemsAsync());
        Assert.Empty(none.Paths);  // signed out: nothing asked
        Assert.Null(await Service(new Answer("{}", HttpStatusCode.Unauthorized)).AmmoAsync());
        Assert.Null(await Service(new Answer("not json")).ItemsAsync());
    }

    sealed class CultureScope : IDisposable
    {
        readonly System.Globalization.CultureInfo before = System.Globalization.CultureInfo.CurrentUICulture;
        public CultureScope(string name) => System.Globalization.CultureInfo.CurrentUICulture = new(name);
        public void Dispose() => System.Globalization.CultureInfo.CurrentUICulture = before;
    }
}
