using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Ui;
using Resurgence.Ui.Pages;

namespace Resurgence.Tests.WebTests;

public sealed class LaunchMapTests : UiContext
{
    [Fact]
    public void EveryReserveButtonSaysTrueOrFalseNeverAnEmptyAttribute()
    {
        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("button[data-reserve]")));
        var states = cut.FindAll("button[data-reserve]").Select(b => b.GetAttribute("aria-pressed")).ToList();
        Assert.All(states, s => Assert.True(s is "true" or "false", s));
        Assert.Single(states, "true");
    }

    // an event reserve shows the event's fixed time instead of the list; without the event the list stays
    [Theory]
    [InlineData("events:running", true)]
    [InlineData(null, false)]
    public void AnEventReserveSaysItsTimeIsFixed(string? mock, bool fixedTime)
    {
        Services.AddSingleton<ISeasonalEventsService>(new Resurgence.Services.Mocks.MockSeasonalEventsService(mock));
        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("button[data-reserve]")));
        cut.WaitForAssertion(() => Assert.Equal(fixedTime, cut.Find("#start-time").TagName == "P"));
        if (fixedTime) Assert.Contains("01:15", cut.Find("#start-time").TextContent);
        if (fixedTime)
        {
            cut.Find("button[data-reserve='9']").Click();  // Bushrangers Run has its own hour
            cut.WaitForAssertion(() => Assert.Contains("04:42", cut.Find("#start-time").TextContent));
        }
    }

    sealed class Recording : IServersService
    {
        public (int Reserve, int Marker)? Started;
        /// <summary>The loadout of every start, in order.</summary>
        public List<int> Loadouts = [];
        public IReadOnlyList<Loadout> Saved = [];
        public Result Answer = Result.Success;
        public IReadOnlyList<MapMarker> Markers = [new(300, MarkerKind.Tower, "Tower 1", 50, 20), new(101, MarkerKind.Lodge, "Lodge 1", 10, 80), new(102, MarkerKind.Lodge, "Lodge 2", 90, 20)];
        public Task<IReadOnlyList<Reserve>> ReservesAsync() => Task.FromResult<IReadOnlyList<Reserve>>([new(2, "Test Reserve")]);
        public Task<IReadOnlyList<MapMarker>> MarkersAsync(int reserve) => Task.FromResult(Markers);
        public Task<IReadOnlyList<GameServer>> ServersAsync() => Task.FromResult<IReadOnlyList<GameServer>>([]);
        public Task<JoinMap> JoinMarkersAsync(long server, int reserve, string? password) => Task.FromResult<JoinMap>(new(null, "Launch.Failed"));
        public Task<IReadOnlyList<Tutorial>> TutorialsAsync() => Task.FromResult<IReadOnlyList<Tutorial>>([]);
        public Task<IReadOnlyList<Loadout>> LoadoutsAsync() => Task.FromResult(Saved);
        public Task<Result> StartSingleAsync(int reserve, int marker, int minutes, int loadout) { Started = (reserve, marker); Loadouts.Add(loadout); return Task.FromResult(Answer); }
        public Task<Result> CreateAsync(NewGame game, int reserve, int marker, int minutes, int loadout) { Started = (reserve, marker); Loadouts.Add(loadout); return Task.FromResult(Answer); }
        public Task<Result> JoinAsync(long server, int marker, string? password, int loadout) => Task.FromResult(Result.Fail("Launch.Failed"));
        public Task<Result> StartTutorialAsync(int id) => Task.FromResult(Result.Success);
    }

    // the start ids are the server's: without a pick, the hunt starts at the first lodge of the reserve, not at a number of the mock
    [Fact]
    public void StartingWithoutAPickUsesTheFirstLodgeOfTheReserve()
    {
        var service = new Recording();
        Services.AddSingleton<IServersService>(service);
        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));

        cut.WaitForAssertion(() => Assert.Null(cut.Find("button.go").GetAttribute("disabled")));
        cut.Find("button.go").Click();
        cut.WaitForAssertion(() => Assert.Equal((2, 101), service.Started));
    }

    // #1628: a start that succeeded puts the picker back to Last used equipment, so the next one sends 0; a refused start keeps the saved loadout for the retry
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public void ASuccessfulStartResetsTheLoadoutPickerAndARefusedOneKeepsIt(int kind, bool succeeds)
    {
        var service = new Recording { Saved = [new(4, "My hunt")], Answer = succeeds ? Result.Success : Result.Fail("Launch.Failed") };
        Services.AddSingleton<IServersService>(service);
        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, kind));
        string Shown() => cut.Find("#loadout .text").TextContent;
        string Go() => kind == 1 ? "button.go" : ".start button.btn-primary";
        cut.WaitForAssertion(() => Assert.Null(cut.Find(Go()).GetAttribute("disabled")));

        cut.Find(".loadout .pop li:nth-child(2) button").Click();
        Assert.Equal("My hunt", Shown());
        cut.Find(Go()).Click();
        cut.WaitForAssertion(() => Assert.Equal([4], service.Loadouts));

        cut.WaitForAssertion(() => Assert.Equal(succeeds ? "Last used equipment" : "My hunt", Shown()));
        cut.WaitForAssertion(() => Assert.Null(cut.Find(Go()).GetAttribute("disabled")));
        cut.Find(Go()).Click();
        cut.WaitForAssertion(() => Assert.Equal([4, succeeds ? 0 : 4], service.Loadouts));
    }

    // #1342: with extra files in the game folder Play opens the dialog first; the hunt starts only after Start anyway (or Move them), and Escape starts nothing
    [Theory]
    [InlineData("mods-anyway", true)]
    [InlineData("mods-move", true)]
    [InlineData("escape", false)]
    public void PlayWithExtraFilesStartsTheHuntOnlyAfterTheAnswer(string button, bool starts)
    {
        var service = new Recording();
        Services.AddSingleton<IServersService>(service);
        Services.AddSingleton<ILauncherBridge>(new Resurgence.Services.Mocks.MockLauncherBridge(Microsoft.Extensions.Logging.Abstractions.NullLogger<Resurgence.Services.Mocks.MockLauncherBridge>.Instance, "mods:play"));
        var modal = Services.GetRequiredService<Resurgence.Ui.Modals.ModalService>();
        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));
        cut.WaitForAssertion(() => Assert.Null(cut.Find("button.go").GetAttribute("disabled")));

        cut.Find("button.go").Click();
        cut.WaitForAssertion(() => Assert.Equal(typeof(Resurgence.Ui.Modals.ModsAtPlayDialog), modal.Type));
        Assert.Null(service.Started); // asked first
        Assert.NotNull(cut.Find("button.go").GetAttribute("disabled")); // a second click would open a second hunt

        var dialog = Render<Resurgence.Ui.Modals.ModsAtPlayDialog>(p => p.Add(x => x.Mods, (ModFiles)modal.Parameters!["Mods"]!).Add(x => x.Done, (TaskCompletionSource<bool>)modal.Parameters!["Done"]!));
        if (button == "escape") dialog.Find(".mods").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" }); else dialog.Find("#" + button).Click();

        if (starts) cut.WaitForAssertion(() => Assert.Equal((2, 101), service.Started));
        else { cut.WaitForAssertion(() => Assert.Null(cut.Find("button.go").GetAttribute("disabled"))); Assert.Null(service.Started); } // the start ended without a hunt
    }

    // the tooltip follows the hover of the list as well as of the map, and goes when the pointer leaves; a click only chooses the start
    [Fact]
    public void HoveringALodgeInTheListShowsItsTooltipAndAClickOnlyChoosesTheStart()
    {
        Services.AddSingleton<IServersService>(new Recording { Markers = [new(7001, MarkerKind.Lodge, "Lodge 1", 10, 80, Description: "One.<br/><b>Common Prey</b><br/>Deer"), new(7002, MarkerKind.Lodge, "Lodge 2", 90, 20, Description: "Two.")] });
        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("button.marker")));

        IElement Second() => cut.FindAll("a").Single(a => a.TextContent == "Lodge 2");  // found again after each redraw
        Second().Click();
        Assert.Contains("Lodge 2", cut.Find(".start-label").TextContent);
        Assert.Empty(cut.FindAll(".tip"));
        Second().MouseEnter();
        Assert.Equal("Lodge 2", cut.Find(".tip .head").TextContent);
        Assert.Equal("Two.", cut.Find(".tip p").TextContent);
        Second().MouseLeave();
        Assert.Empty(cut.FindAll(".tip"));
    }

    // the player's placed items are markers of the reserve: a tent is listed and can be picked as the start, a stand or a caller is only shown
    [Fact]
    public void APlacedTentIsPickedAsTheStartAndTheOtherPlacedItemsAreOnlyShown()
    {
        var service = new Recording { Markers = [new(101, MarkerKind.Lodge, "Lodge 1", 10, 80), new(-501, MarkerKind.Tent, "Test Tent", 50, 50), new(-502, MarkerKind.TreeStand, "Test Stand", 20, 20), new(-503, MarkerKind.Caller, "Test Caller", 70, 70), new(-504, MarkerKind.Bait, "Test Barrel", 40, 60)] };
        Services.AddSingleton<IServersService>(service);
        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));

        cut.WaitForAssertion(() => Assert.Null(cut.Find("button.go").GetAttribute("disabled")));
        Assert.Equal(["Test Stand", "Test Caller", "Test Barrel"], cut.FindAll("button.marker[disabled]").Select(b => b.GetAttribute("aria-label")));  // shown, not a start
        Assert.Empty(cut.FindAll("p.no-tents"));
        cut.FindAll("a").Single(a => a.TextContent == "Test Tent").Click();
        cut.Find("button.go").Click();
        cut.WaitForAssertion(() => Assert.Equal((2, -501), service.Started));
    }

    sealed class Events(SeasonalEvents state) : ISeasonalEventsService
    {
        public bool Play = state.Play, Fail;
        public Task? Gate;
        public Task<SeasonalEvents> GetAsync() => Task.FromResult(state);
        public Task<EventPanelData?> PanelAsync(bool fresh = false) => Task.FromResult<EventPanelData?>(null);
        public async Task<Result> SetAsync(bool play) { if (Gate is not null) await Gate; if (Fail) return Result.Fail("Events.Failed"); Play = play; return Result.Success; }
    }

    // the game's reserve 1 is the launch map's reserve 2
    [Theory]
    [InlineData(true, "halloween_2026", new[] { 0, 1, 2 }, true, true)]
    [InlineData(true, "halloween_2026", new int[0], true, true)]        // no reserves listed: every reserve
    [InlineData(false, "halloween_2026", new[] { 0, 1, 2 }, true, false)]  // the player opted out
    [InlineData(true, "halloween_2026", new[] { 8, 9 }, true, false)]    // not this reserve
    [InlineData(true, "halloween_2026", new[] { 0, 1, 2 }, false, false)] // the operator has no picture of the event
    [InlineData(true, null, new int[0], true, false)]                    // no event runs
    public void TheBadgeIsTheEventsPictureWhileItRunsForAPlayerWhoPlaysAndTheOperatorHasIt(bool play, string? name, int[] reserves, bool hasPicture, bool event_)
    {
        var pictures = new Dictionary<string, string> { ["reserve-02.png"] = "1" };
        if (hasPicture) pictures["reserve-02-halloween-2026.png"] = "1";
        Services.AddSingleton(new AssetImages(pictures));
        Services.AddSingleton<IServersService>(new Recording());
        Services.AddSingleton<ISeasonalEventsService>(new Events(new(play, name, reserves)));

        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));

        cut.WaitForAssertion(() => Assert.Contains(event_ ? "/images/reserve-02-halloween-2026.png?" : "/images/reserve-02.png?", cut.Find("button[data-reserve='2'] img").GetAttribute("src")));
    }

    [Fact]
    public void WithoutAPictureTheBadgeSlotKeepsTheNormalName()
    {
        Services.AddSingleton<IServersService>(new Recording());
        Services.AddSingleton<ISeasonalEventsService>(new Events(new(true, "halloween_2026", [1])));  // no pictures at all

        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));

        cut.WaitForAssertion(() => Assert.Equal("reserve-02", cut.Find("button[data-reserve='2'] [role=img]").GetAttribute("aria-label")));
    }

    // the switch on the start screen is the Settings menu's setting; the badge follows it at once
    [Fact]
    public void WhileAnEventRunsTheSwitchIsShownAndTogglingItChangesTheBadge()
    {
        Services.AddSingleton(new AssetImages(new Dictionary<string, string> { ["reserve-02.png"] = "1", ["reserve-02-halloween-2026.png"] = "1" }));
        Services.AddSingleton<IServersService>(new Recording());
        var events = new Events(new(true, "halloween_2026", [1]));
        Services.AddSingleton<ISeasonalEventsService>(events);

        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));

        cut.WaitForAssertion(() => Assert.Contains("halloween-2026", cut.Find("button[data-reserve='2'] img").GetAttribute("src")));
        Assert.Contains("Halloween 2026", cut.Find(".event-switch p").TextContent);
        cut.Find("#play-events-inline").Change(false);

        cut.WaitForAssertion(() => Assert.DoesNotContain("halloween-2026", cut.Find("button[data-reserve='2'] img").GetAttribute("src")));
        Assert.False(events.Play);
    }

    [Fact]
    public void WithoutAnEventNeitherTheLineNorTheSwitchIsShown()
    {
        Services.AddSingleton<IServersService>(new Recording());
        Services.AddSingleton<ISeasonalEventsService>(new Events(new(true, null, [])));

        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("button[data-reserve]")));
        Assert.Empty(cut.FindAll(".event-switch"));
    }

    [Fact]
    public void AFailedSaveTurnsTheSwitchBack()
    {
        Services.AddSingleton<IServersService>(new Recording());
        Services.AddSingleton<ISeasonalEventsService>(new Events(new(true, "halloween_2026", [1])) { Fail = true });

        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#play-events-inline")));
        cut.Find("#play-events-inline").Change(false);

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".event-switch .error")));
        Assert.True(cut.Find("#play-events-inline").HasAttribute("checked"));
    }

    // the launch map redraws every half second: that must not put the old value back while the save runs
    [Fact]
    public void ARedrawDuringTheSaveKeepsTheSwitch()
    {
        Services.AddSingleton<IServersService>(new Recording());
        var gate = new TaskCompletionSource();
        var events = new Events(new(true, "halloween_2026", [1])) { Gate = gate.Task };
        Services.AddSingleton<ISeasonalEventsService>(events);

        var cut = Render<LaunchMap>(p => p.Add(m => m.Kind, 1));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#play-events-inline")));
        cut.Find("#play-events-inline").Change(false);
        cut.Render();
        Assert.False(cut.Find("#play-events-inline").HasAttribute("checked"));
        gate.SetResult();

        cut.WaitForAssertion(() => Assert.False(events.Play));
        Assert.False(cut.Find("#play-events-inline").HasAttribute("checked"));
    }
}
