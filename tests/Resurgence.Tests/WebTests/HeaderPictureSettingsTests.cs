using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui;
using Resurgence.Ui.Pages;

namespace Resurgence.Tests.WebTests;

/// <summary>Settings → Profile settings: the player chooses the profile header picture among the unlocked ones (#938), on the live site and in the mock.</summary>
public sealed class HeaderPictureSettingsTests : UiContext
{
    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.Method, request.RequestUri!.AbsolutePath, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            return answer(request);
        }
    }

    static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    static ServerAccountService Make(Fake fake, string? session = "abc") =>
        new(new HttpClient(fake) { BaseAddress = new Uri("http://server.test") }, new ServerCookie { Value = session }, new MockAccountService(), NullLogger<ServerAccountService>.Instance);

    [Fact]
    public async Task TheServersUnlockedPicturesAndTheChosenOneAreRead()
    {
        var fake = new Fake(_ => Json("""{"current":"species_2.png","pictures":[{"file":"species_1.png","title":"Animals"},{"file":"species_2.png","title":"Animals"}]}"""));
        var choices = await Make(fake).HeaderPicturesAsync();
        Assert.Equal("species_2.png", choices.Current);
        Assert.Equal([new HeaderPicture("species_1.png", "Animals"), new HeaderPicture("species_2.png", "Animals")], choices.Pictures);
        Assert.Equal("profile-bg-species_2", choices.Pictures[1].Slot);  // the slot the profile draws it in
        Assert.Equal((HttpMethod.Get, "/account/headers"), (fake.Seen[0].Method, fake.Seen[0].Path));

        Assert.Empty((await Make(fake, session: null).HeaderPicturesAsync()).Pictures);  // signed out: nothing, and no request
        Assert.Single(fake.Seen);
        Assert.Empty((await Make(new Fake(_ => new(HttpStatusCode.NotFound))).HeaderPicturesAsync()).Pictures);
    }

    [Fact]
    public async Task AChoiceIsAFormWithTheFileAndAnEmptyOneIsTheDefault()
    {
        var fake = new Fake(_ => Json("""{"current":null,"pictures":[]}"""));
        Assert.True((await Make(fake).SetHeaderPictureAsync("species_1.png")).Ok);
        Assert.True((await Make(fake).SetHeaderPictureAsync("")).Ok);
        Assert.Equal([(HttpMethod.Post, "/account/header", "file=species_1.png"), (HttpMethod.Post, "/account/header", "file=")], fake.Seen);
        Assert.False((await Make(new Fake(_ => new(HttpStatusCode.NotFound))).SetHeaderPictureAsync("species_9.png")).Ok);
    }

    [Fact]
    public void TheProfileSettingsListTheUnlockedPicturesByCategoryMarkTheChosenAndSaveAClick()
    {
        var current = "species_2.png";
        var fake = new Fake(r => Json($$"""{"current":{{(current.Length == 0 ? "null" : $"\"{current}\"")}},"pictures":[{"file":"species_1.png","title":"Animals"},{"file":"species_2.png","title":"Animals"},{"file":"exploration_1.png","title":"Exploration"}]}"""));
        Services.AddSingleton<IAccountService>(Make(fake));
        Services.GetRequiredService<HostMode>().Live = true;
        var cut = Render<Settings>(p => p.Add(s => s.Tab, "profile"));
        cut.WaitForAssertion(() => Assert.Equal(4, cut.FindAll("button.head").Count));
        Assert.Equal(["Profile settings"], cut.FindAll("nav.menu li.on a").Select(a => a.TextContent.Trim()));
        Assert.Equal(["Animals", "Exploration"], cut.FindAll("h5").Select(h => h.TextContent.Trim()));
        Assert.Equal("Default", cut.Find("button.head").TextContent.Trim());
        Assert.Equal(["profile-bg-species_1", "profile-bg-species_2", "profile-bg-exploration_1"], cut.FindAll("button.head .asset-slot").Select(s => s.GetAttribute("aria-label")));
        Assert.Equal(["pick head default", "pick head", "pick head on", "pick head"], cut.FindAll("button.head").Select(b => b.ClassName!.Trim()));
        Assert.Equal(["false", "false", "true", "false"], cut.FindAll("button.head").Select(b => b.GetAttribute("aria-pressed")));
        Assert.Empty(cut.FindAll("p.hint"));

        current = "exploration_1.png";
        cut.FindAll("button.head")[3].Click();
        cut.WaitForAssertion(() => Assert.Equal(["pick head default", "pick head", "pick head", "pick head on"], cut.FindAll("button.head").Select(b => b.ClassName!.Trim())));
        Assert.Contains((HttpMethod.Post, "/account/header", "file=exploration_1.png"), fake.Seen);

        current = "";
        cut.FindAll("button.head")[0].Click();  // the default one
        cut.WaitForAssertion(() => Assert.Equal("pick head default on", cut.Find("button.head").ClassName!.Trim()));
        Assert.Contains((HttpMethod.Post, "/account/header", "file="), fake.Seen);
    }

    [Fact]
    public void EachPictureIsNamedByItsCategoryAndLevelInThePlayersLanguage()
    {
        Services.AddSingleton<IAccountService>(Make(new Fake(_ => Json("""{"current":null,"pictures":[{"file":"weapons_5.png","title":"Weapons"},{"file":"exploration_1.png","title":"Exploration"},{"file":"holiday_2017_banner.png","title":"Events"}]}"""))));
        Services.GetRequiredService<HostMode>().Live = true;
        var cut = Render<Settings>(p => p.Add(s => s.Tab, "profile"));
        cut.WaitForAssertion(() => Assert.Equal(4, cut.FindAll("button.head").Count));
        Assert.Equal(["Weapons 5", "Exploration 1", "Seasonal events"], cut.FindAll("button.head:not(.default)").Select(b => b.GetAttribute("aria-label")));
        Assert.Equal(["Weapons", "Exploration", "Seasonal events"], cut.FindAll("h5").Select(h => h.TextContent.Trim()));
        var old = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new("fr");
            var fr = Render<Settings>(p => p.Add(s => s.Tab, "profile"));
            fr.WaitForAssertion(() => Assert.Equal(4, fr.FindAll("button.head").Count));
            Assert.Equal(["Armes 5", "Exploration 1", "Événements saisonniers"], fr.FindAll("button.head:not(.default)").Select(b => b.GetAttribute("aria-label")));
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = old; }
    }

    [Fact]
    public void ThePageSaysSoWhenNothingIsUnlockedYetAndTheDefaultStaysTheChoice()
    {
        Services.AddSingleton<IAccountService>(Make(new Fake(_ => Json("""{"current":null,"pictures":[]}"""))));
        Services.GetRequiredService<HostMode>().Live = true;
        var cut = Render<Settings>(p => p.Add(s => s.Tab, "profile"));
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("p.hint")));
        Assert.Equal("You have not unlocked a header picture yet.", cut.Find("p.hint").TextContent.Trim());
        Assert.Equal(["pick head default on"], cut.FindAll("button.head").Select(b => b.ClassName!.Trim()));
    }

    [Fact]
    public void TheMockOffersSomePicturesAndKeepsTheVisitorsChoice()
    {
        var cut = Render<Settings>(p => p.Add(s => s.Tab, "profile"));
        cut.WaitForAssertion(() => Assert.Equal(10, cut.FindAll("button.head").Count));
        Assert.Equal(["Animals", "Weapons", "Exploration"], cut.FindAll("h5").Select(h => h.TextContent.Trim()));
        cut.FindAll("button.head")[2].Click();
        cut.WaitForAssertion(() => Assert.Equal("pick head on", cut.FindAll("button.head")[2].ClassName!.Trim()));
    }
}
