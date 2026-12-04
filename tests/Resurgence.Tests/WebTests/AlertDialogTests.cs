using Bunit;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

public sealed class AlertDialogTests : UiContext
{
    IRenderedComponent<AlertDialog> Dialog(TaskCompletionSource<bool> answer, int wait, TimeSpan? tick = null) =>
        Render<AlertDialog>(p => p.Add(d => d.Text, "sure?").Add(d => d.Answer, answer).Add(d => d.Wait, wait).Add(d => d.Tick, tick ?? TimeSpan.FromHours(1)));

    [Fact]
    public void YesStaysDisabledWithTheSecondsLeftAndAClickDoesNothingBeforeTheCountdownEnds()
    {
        var answer = new TaskCompletionSource<bool>();
        var cut = Dialog(answer, 15);

        var yes = cut.Find("button.btn-primary");
        Assert.True(yes.HasAttribute("disabled"));
        Assert.Contains("(15)", yes.TextContent);
        Assert.False(cut.Find("button.btn-inverse").HasAttribute("disabled"));
        yes.Click();
        Assert.False(answer.Task.IsCompleted);
    }

    [Fact]
    public void YesIsEnabledOnceTheCountdownHasEndedAndAnswersYes()
    {
        var answer = new TaskCompletionSource<bool>();
        var cut = Dialog(answer, 2, TimeSpan.FromMilliseconds(10));

        cut.WaitForAssertion(() => Assert.False(cut.Find("button.btn-primary").HasAttribute("disabled")));
        Assert.DoesNotContain("(", cut.Find("button.btn-primary").TextContent);
        cut.Find("button.btn-primary").Click();
        Assert.True(answer.Task.Result);
    }

    [Fact]
    public void NoAnswersNoWhileTheCountdownRuns()
    {
        var answer = new TaskCompletionSource<bool>();
        Dialog(answer, 15).Find("button.btn-inverse").Click();
        Assert.False(answer.Task.Result);
    }

    [Fact]
    public void WithoutAWaitYesIsEnabledAtOnce()
    {
        var cut = Dialog(new TaskCompletionSource<bool>(), 0);
        Assert.False(cut.Find("button.btn-primary").HasAttribute("disabled"));
    }
}
