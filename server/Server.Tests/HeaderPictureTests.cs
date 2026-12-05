using System.Text;
using System.Text.Json.Nodes;
using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>The profile header picture the player chooses among the unlocked ones (#938): which pictures an account has unlocked, the routes, and where the choice shows.</summary>
public class HeaderPictureTests : StateTestBase
{
    const long B = 8;
    static readonly JsonObject Cfg = new(Replay.HostKeys.Select(k => KeyValuePair.Create(k, (JsonNode?)(k[..^"_host".Length] + ".test"))));

    // invented catalogue: Animals has three levels (the 1st and 25th thresholds of both achievements earn the first two), Exploration two, Events one picture for two triggers and no achievement, Daily none
    static JsonObject Catalogue()
    {
        var app = APP;
        app["achievement_categories"] = JsonNode.Parse("""
            {"0": {"id": 0, "title": "Animals", "backgrounds": {"1": "species_1.png", "2": "species_2.png", "3": "species_3.png"}, "achievements": [0, 1]},
             "2": {"id": 2, "title": "Exploration", "backgrounds": {"1": "exploration_1.png", "2": "exploration_2.png"}, "achievements": [25, 26]},
             "3": {"id": 3, "title": "Events", "backgrounds": {"1": "holiday_banner.png", "2": "holiday_banner.png"}, "achievements": []},
             "4": {"id": 4, "title": "Daily Missions", "backgrounds": []}}
            """);
        return app;
    }

    static JsonObject Connect()
    {
        var connect = CONNECT;
        connect["achievements"] = JsonNode.Parse("""
            [{"id": 0, "category": 0, "title": "%d Test Deer", "value": "animal.TEST_DEER.ethical_kills", "triggers": [1, 25, 100]},
             {"id": 1, "category": 0, "title": "%d Test Duck", "value": "animal.TEST_DUCK.ethical_kills", "triggers": [1, 25, 100, 250]},
             {"id": 25, "category": 2, "title": "%d km", "value": "distance", "triggers": [10, 42]},
             {"id": 26, "category": 2, "title": "%d hours", "value": "duration", "triggers": [1, 24]}]
            """);
        return connect;
    }

    async Task<Loopback> Start()
    {
        state = new State(Db, Py.DumpBytes(Connect()), BASE, ICON, Catalogue(), LOCALE, TEXTURES, offline: false);
        state.CreateAccount(B, "second");
        var table = new Replay.HarTable();
        table.Entries[new("POST", "gameserver.test", Replay.CONNECT, null)] = new Replay.Hit(2, "", 200, [], "{}"u8.ToArray());
        return await Loopback.StartAsync(new Replay.Game(table, Cfg, state, tmp), tmp);
    }

    void Earn(long id, long category, string triggers)
    {
        using var con = state.Store.Open(B);
        con.Begin();
        PlayerRows.AddAchievement(con, id, category, 0, 0, O(triggers));
        con.Commit();
    }

    void Extra(string path, string json)
    {
        using var con = state.Store.Open(B);
        con.Begin();
        PlayerRows.SetExtra(con, path, JsonNode.Parse(json));
        con.Commit();
    }

    static string[] Files(JsonNode choices) => [.. choices["pictures"]!.AsArray().Select(p => (string)p!["file"]!)];

    [Fact]
    public async Task APictureIsUnlockedWhenEveryAchievementOfItsCategoryHasEarnedItsThreshold()
    {
        await using var server = await Start();
        Assert.Empty(Files(state.HeaderChoices(B)));  // nothing earned
        Earn(0, 0, """{"1": 1700000000, "25": 1700000000, "100": 0}""");
        Assert.Empty(Files(state.HeaderChoices(B)));  // the other achievement of the category has none yet
        Earn(1, 0, """{"1": 1700000000, "25": 0, "100": 0, "250": 0}""");
        Assert.Equal(["species_1.png"], Files(state.HeaderChoices(B)));  // the first level: both have their first threshold; the second needs both
        Earn(1, 0, """{"1": 1700000000, "25": 1700000000, "100": 0, "250": 0}""");
        Earn(25, 2, """{"10": 1700000000, "42": 0}""");
        Earn(26, 2, """{"1": 1700000000, "24": 0}""");
        Assert.Equal(["species_1.png", "species_2.png", "exploration_1.png"], Files(state.HeaderChoices(B)));
        Eq("""[{"file": "species_1.png", "title": "Animals"}, {"file": "species_2.png", "title": "Animals"}, {"file": "exploration_1.png", "title": "Exploration"}]""", state.HeaderChoices(B)["pictures"]);
    }

    [Fact]
    public async Task APictureTheOriginalGrantedIsUnlockedOnlyWhenTheCatalogueHasIt()
    {
        await using var server = await Start();
        Extra("game_user_backgrounds.json", """
            [{"id": 0, "category_id": 0, "trigger": 0, "url": "none", "active": false}, {"id": -1, "category_id": 0, "trigger": 0, "url": "most_recent", "active": true},
             {"id": 450, "category_id": 3, "trigger": 2, "url": "holiday_banner.png", "active": false}, {"id": 451, "category_id": 3, "trigger": 1, "url": "../x.png", "active": false},
             {"id": 452, "category_id": 3, "trigger": 3, "url": 7, "active": false}]
            """);
        Eq("""[{"file": "holiday_banner.png", "title": "Events"}]""", state.HeaderChoices(B)["pictures"]);  // once, though two triggers name it; no file of the catalogue's is none, most_recent or a path
        Assert.False(state.SetHeaderPicture(B, "../x.png"));
        Assert.False(state.SetHeaderPicture(B, "none"));
        Assert.True(state.SetHeaderPicture(B, "holiday_banner.png"));
    }

    [Fact]
    public async Task TheHeaderARestoredProfileShowsIsUnlockedEvenWhenTheThresholdsAreNotReachedNow()
    {
        await using var server = await Start();
        Extra("game_user_8_profile.json", """{"background": "species_3.png"}""");
        Eq("""[{"file": "species_3.png", "title": "Animals"}]""", state.HeaderChoices(B)["pictures"]);  // no achievement earned, the profile shows it
        Assert.True(state.SetHeaderPicture(B, "species_3.png"));
        Assert.Equal("species_3.png", (string?)state.HeaderChoices(B)["current"]);
        Extra("game_user_8_profile.json", """{"background": "exploration_3.png"}""");  // a picture the catalogue lacks is not offered
        Assert.Empty(Files(state.HeaderChoices(B)));
        Extra("game_user_8_profile.json", """{"background": 3}""");
        Assert.Empty(Files(state.HeaderChoices(B)));
    }

    [Fact]
    public void AServerWithoutTheCatalogueOffersNothing()
    {
        state = new State(Db, Py.DumpBytes(Connect()), BASE, ICON, APP, LOCALE, TEXTURES, offline: false);
        state.CreateAccount(B, "second");
        Earn(0, 0, """{"1": 1700000000}""");
        Assert.Empty(Files(state.HeaderChoices(B)));
        Assert.False(state.SetHeaderPicture(B, "species_1.png"));
    }

    [Fact]
    public async Task TheChosenPictureIsTheProfilesHeaderOnTheWebsiteAndInTheGameUntilTheDefaultIsChosenAgain()
    {
        await using var server = await Start();
        Earn(0, 0, """{"1": 1700000000, "25": 0, "100": 0}""");
        Earn(1, 0, """{"1": 1700000000, "25": 0, "100": 0, "250": 0}""");
        Extra("game_user_8_profile.json", """{"background": "exploration_3.png", "ribbon": "moose.png"}""");
        var cookie = ("Cookie", $"{SignIn.SessionCookie}={state.Store.CreateWebSession(B, TimeSpan.FromHours(1))}");
        var own = ("X-Requested-With", "XMLHttpRequest");
        Task<Reply> Post(string form, params (string, string)[] headers) => server.SendAsync("POST", "web.test", "/account/header", headers, Encoding.ASCII.GetBytes(form));
        async Task<JsonNode?> Website() => JsonNode.Parse((await server.SendAsync("GET", "web.test", "/hunters/second", [cookie])).Body)!["background"];
        JsonNode? Game() => JsonNode.Parse(state.UserProfileReply(B))!["background"];

        Assert.Equal(401, (await server.SendAsync("GET", "web.test", "/account/headers", [])).Status);
        Assert.Equal(401, (await Post("file=species_1.png", own)).Status);
        Assert.Equal(400, (await Post("file=species_1.png", cookie)).Status);  // not from our page
        Assert.Equal(400, (await Post("", cookie, own)).Status);  // no file at all is not the default one
        Eq("""{"current": null, "pictures": [{"file": "species_1.png", "title": "Animals"}]}""", JsonNode.Parse((await server.SendAsync("GET", "web.test", "/account/headers", [cookie])).Body));
        Assert.Equal(("exploration_3.png", "exploration_3.png"), ((string?)await Website(), (string?)Game()));  // the restored one until a choice

        Assert.Equal(404, (await Post("file=species_2.png", cookie, own)).Status);  // not unlocked yet
        Assert.Equal(404, (await Post("file=exploration_3.png", cookie, own)).Status);  // the restored background is not on the list: only a listed picture can be chosen
        Assert.Equal(404, (await Post("file=..%2Fspecies_1.png", cookie, own)).Status);
        Assert.Equal("exploration_3.png", (string?)await Website());

        Eq("""{"current": "species_1.png", "pictures": [{"file": "species_1.png", "title": "Animals"}]}""", JsonNode.Parse((await Post("file=species_1.png", cookie, own)).Body));
        Assert.Equal(("species_1.png", "species_1.png"), ((string?)await Website(), (string?)Game()));
        Assert.Equal("moose.png", (string?)JsonNode.Parse((await server.SendAsync("GET", "web.test", "/hunters/second", [cookie])).Body)!["ribbon"]);  // the rest of the header is as before

        Assert.Equal(200, (await Post("file=", cookie, own)).Status);  // back to the default
        Assert.Null(JsonNode.Parse((await server.SendAsync("GET", "web.test", "/account/headers", [cookie])).Body)!["current"]);
        Assert.Equal(("exploration_3.png", "exploration_3.png"), ((string?)await Website(), (string?)Game()));
    }

    [Fact]
    public void ADatabaseWithoutTheHeaderColumnGetsIt()
    {
        var file = Path.Combine(tmp, "header.db");
        var store = new Store(file);
        store.CreateAccount(5, "old", new JsonObject());
        using (var con = store.Open())
            con.Exec("ALTER TABLE accounts DROP COLUMN header_picture");  // an older server's database: the step is guarded by the column, so the version stays
        var migrated = new Store(file);
        Assert.Equal("", migrated.HeaderPictureOf(5));  // the default for every account before
        migrated.SetHeaderPicture(5, "species_1.png");
        Assert.Equal("species_1.png", migrated.HeaderPictureOf(5));
        Assert.Equal("", migrated.HeaderPictureOf(6));  // an account that does not exist has none
    }
}
