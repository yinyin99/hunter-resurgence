using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui;
using Resurgence.Ui.Shell;

namespace Resurgence.Tests.WebTests;

public sealed class FriendsDropdownTests : UiPageContext
{
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    ServiceSpy<IFriendsService>? spy;

    void Friends(string? mock = null) => Services.AddSingleton(ServiceSpy<IFriendsService>.Wrap(new MockFriendsService(mock), out spy));

    [Fact]
    public void TheListShowsMyFriendsWithTheirOnlineDotAndAMessageLink()
    {
        Friends();
        var cut = Render<FriendsDropdown>();

        Assert.Equal(T("Friends.Title", 3), cut.Find("div.top:not(.cycle-bar) .title").TextContent);
        var rows = cut.FindAll("ul.list > li");
        Assert.Equal(3, rows.Count);
        Assert.Equal("/profile/Ranger_Test", rows[0].QuerySelector("a.handle")!.GetAttribute("href"));
        Assert.Single(rows[0].QuerySelectorAll(".online"));
        Assert.Empty(rows[1].QuerySelectorAll(".online"));
        Assert.Equal("/new-message/Moss_Walker", rows[1].QuerySelector("a.btn-primary")!.GetAttribute("href"));
        Assert.Empty(cut.FindAll(".requests"));
    }

    [Fact]
    public void OnTheLiveSiteTheFriendsHaveTheirMessageLinkToo()
    {
        Friends();
        Services.GetRequiredService<HostMode>().Live = true;
        var cut = Render<FriendsDropdown>();
        Assert.Equal(["/new-message/Ranger_Test", "/new-message/Moss_Walker", "/new-message/Hunter02"], cut.FindAll("a[href^='/new-message']").Select(a => a.GetAttribute("href")!));
        Assert.Equal(3, cut.FindAll("li button").Count);
    }

    [Fact]
    public void RemovingTheLastFriendLeavesTheEmptyNotice()
    {
        Friends();
        var cut = Render<FriendsDropdown>();
        for (var left = 2; left >= 0; left--)
        {
            Click(cut, "ul.list > li button.btn-inverse");
            Modal.Parameters!.Values.OfType<TaskCompletionSource<bool>>().Single().SetResult(true);
            cut.WaitForAssertion(() => Assert.Equal(T("Friends.Title", left), cut.Find("div.top:not(.cycle-bar) .title").TextContent), Wait);
        }
        Assert.Equal(T("Friends.None"), cut.Find("li.empty").TextContent);
    }

    [Fact]
    public void RequestsCycleBothWaysAndWrapAround()
    {
        Friends("friends:requests");
        var cut = Render<FriendsDropdown>();
        Assert.Equal(T("Friends.Request", 1, 3), cut.Find(".requests .title").TextContent);
        Assert.Equal("Quiet_Buck", cut.Find(".request .handle").TextContent);

        cut.Find("button.cycle.right").Click();
        Assert.Equal(T("Friends.Request", 2, 3), cut.Find(".requests .title").TextContent);
        Assert.Equal("Grey_Falcon", cut.Find(".request .handle").TextContent);
        cut.Find("button.cycle.left").Click();
        cut.Find("button.cycle.left").Click();
        Assert.Equal(T("Friends.Request", 3, 3), cut.Find(".requests .title").TextContent);
        cut.Find("button.cycle.right").Click();
        Assert.Equal("Quiet_Buck", cut.Find(".request .handle").TextContent);
        Assert.Equal("/profile/Quiet_Buck", cut.Find(".request .content a").GetAttribute("href"));
    }

    [Fact]
    public void AcceptingAndDecliningAnswerTheRequestAndTellTheStatusBar()
    {
        Friends("friends:requests");
        var changed = 0;
        var cut = Render<FriendsDropdown>(p => p.Add(c => c.Changed, () => changed++));

        cut.Find(".answer .btn-primary").Click();
        cut.WaitForAssertion(() => Assert.Equal(1, changed), Wait);
        Assert.Contains("AcceptAsync(Quiet_Buck)", spy!.Calls);
        Assert.Equal(T("Friends.Title", 4), cut.Find("div.top:not(.cycle-bar) .title").TextContent);
        Assert.Contains("Quiet_Buck", cut.Find("ul.list").TextContent);
        Assert.Equal(T("Friends.Request", 1, 2), cut.Find(".requests .title").TextContent);

        cut.Find(".answer .btn-inverse").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, changed), Wait);
        Assert.Contains("DeclineAsync(Grey_Falcon)", spy.Calls);
        Assert.DoesNotContain("Grey_Falcon", cut.Find("ul.list").TextContent);
        Assert.Equal(T("Friends.Request", 1, 1), cut.Find(".requests .title").TextContent);
    }

    [Fact]
    public void ASearchStartsAtThreeCharactersAfterThePauseAndOnlyTheLastTextIsAsked()
    {
        Friends();
        var cut = Render<FriendsDropdown>();

        Input(cut, "input.field", "Hu");
        Assert.Empty(cut.FindAll(".results"));
        Input(cut, "input.field", "Hun");
        Input(cut, "input.field", "Hunt");
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".results")), Wait);

        Assert.Equal(["SearchAsync(Hunt)"], spy!.Calls.Where(c => c.StartsWith("SearchAsync")));
        Assert.Equal(T("Friends.Results", 3), cut.Find(".results .title").TextContent);
        Assert.Empty(cut.FindAll("ul.list > li.empty"));
        var rows = cut.FindAll(".results li");
        Assert.Equal(["Hunter02", "Hunter03", "Hunter04"], rows.Select(r => r.QuerySelector("a.handle")!.TextContent));
        Assert.Equal(T("Friends.Remove"), rows[0].QuerySelector("button")!.TextContent); // a friend
        Assert.Equal(T("Friends.SendRequest"), rows[1].QuerySelector("button")!.TextContent);

        Input(cut, "input.field", "Hu"); // shorter text: the friends list is back
        Assert.Empty(cut.FindAll(".results"));
        Assert.Equal(3, cut.FindAll("ul.list > li").Count);
    }

    [Fact]
    public void SendingARequestMarksThatPlayerAsSent()
    {
        Friends();
        var cut = Render<FriendsDropdown>();
        Input(cut, "input.field", "Pine");
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".results li")), Wait);

        Click(cut, ".results li button.btn-primary");

        Assert.Contains("SendRequestAsync(Pine_Walker)", spy!.Calls);
        var sent = cut.Find(".results li button");
        Assert.True(sent.HasAttribute("disabled"));
        Assert.Equal(T("Friends.RequestSent"), sent.TextContent);
    }

    [Fact]
    public async Task AnEarlierRequestReadsAsPendingInTheResults()
    {
        var old = new MockFriendsService();
        await old.SendRequestAsync("River_Test");
        Services.AddSingleton<IFriendsService>(old);
        var cut = Render<FriendsDropdown>();
        Input(cut, "input.field", "River");
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".results li")), Wait);
        Assert.Equal(T("Prof.RequestPending"), cut.Find(".results li button").TextContent);
    }

    [Fact]
    public void ASearchWithNoHunterAndOneTheServerRefusesEachSayWhy()
    {
        Friends();
        var cut = Render<FriendsDropdown>();
        Input(cut, "input.field", "zzzz");
        cut.WaitForAssertion(() => Assert.Equal(T("Friends.NoHunters"), cut.Find(".results .notice").TextContent), Wait);

        spy!.Replace[nameof(IFriendsService.SearchAsync)] = _ => Task.FromResult<IReadOnlyList<Friend>?>(null);
        Input(cut, "input.field", "abcd");
        cut.WaitForAssertion(() => Assert.Equal(T("Friends.SearchLimit"), cut.Find(".results .notice").TextContent), Wait);
        Assert.Empty(cut.FindAll(".results li"));
    }

    [Fact]
    public void RemovingAFriendAsksFirstAndKeepsThePopoverOpen()
    {
        Friends();
        var shell = JSInterop.SetupModule("./_content/Resurgence.Ui/shell.js");
        shell.SetupVoid("showPopover", "friends").SetVoidResult();
        var cut = Render<FriendsDropdown>();

        cut.Find("ul.list > li button.btn-inverse").Click();
        Assert.Equal(T("Friends.RemoveConfirm", "Ranger_Test"), AlertText);
        Modal.Parameters!.Values.OfType<TaskCompletionSource<bool>>().Single().SetResult(false); // No
        cut.WaitForAssertion(() => shell.VerifyInvoke("showPopover"), Wait);
        Assert.DoesNotContain(spy!.Calls, c => c.StartsWith("RemoveAsync"));
        Assert.Equal(3, cut.FindAll("ul.list > li").Count);

        Click(cut, "ul.list > li button.btn-inverse");
        Modal.Parameters!.Values.OfType<TaskCompletionSource<bool>>().Single().SetResult(true); // Yes

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("ul.list > li").Count), Wait);
        Assert.Contains("RemoveAsync(Ranger_Test)", spy.Calls);
    }

    [Fact]
    public void SendMessageClosesTheListThroughThePage()
    {
        Friends();
        var shell = JSInterop.SetupModule("./_content/Resurgence.Ui/shell.js");
        shell.SetupVoid("hidePopover", "friends").SetVoidResult();
        var cut = Render<FriendsDropdown>();

        cut.Find("ul.list > li a.btn-primary").Click();

        cut.WaitForAssertion(() => shell.VerifyInvoke("hidePopover"));
    }
}
