using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui.Components;

namespace Resurgence.Tests.WebTests;

public sealed class EmailCodeTests : UiPageContext
{
    ServiceSpy<ISessionService> Sessions(Action<ServiceSpy<ISessionService>>? set = null)
    {
        Services.AddSingleton(ServiceSpy<ISessionService>.Wrap(new MockSessionService(), out var spy));
        set?.Invoke(spy);
        return spy;
    }

    [Fact]
    public void TheButtonWaitsForAnAddressThenAskForTheCodeAndAGoodCodeSignsIn()
    {
        var spy = Sessions();
        var done = 0;
        var cut = Render<EmailCode>(p => p.Add(c => c.Done, () => done++));
        var submit = cut.Find("button[type=submit]");
        Assert.True(submit.HasAttribute("disabled"));

        cut.Find("input[name=email]").Input("not-an-address");
        Assert.True(cut.Find("button[type=submit]").HasAttribute("disabled"));
        cut.Find("input[name=email]").Input("hunter@example.test");
        Assert.False(cut.Find("button[type=submit]").HasAttribute("disabled"));
        cut.Find("form").Submit();

        Assert.Contains("RequestCodeAsync(hunter@example.test)", spy.Calls);
        Assert.Equal(T("Signin.Sent", "hunter@example.test"), cut.Find("p.su-hint").TextContent);
        cut.Find("input[name=code]").Input("12345");
        Assert.True(cut.Find("button[type=submit]").HasAttribute("disabled"));
        cut.Find("input[name=code]").Input("12a456");
        Assert.True(cut.Find("button[type=submit]").HasAttribute("disabled"));
        cut.Find("input[name=code]").Input("123456");
        cut.Find("form").Submit();

        Assert.Contains("SignInAsync(hunter@example.test, 123456, False)", spy.Calls);
        Assert.Equal(1, done);
    }

    [Fact]
    public void ARegistrationTellsTheSessionTheAccountIsNew()
    {
        var spy = Sessions();
        var cut = Render<EmailCode>(p => p.Add(c => c.Register, true));
        cut.Find("input[name=email]").Input("new@example.test");
        cut.Find("form").Submit();
        cut.Find("input[name=code]").Input("000000");
        cut.Find("form").Submit();
        Assert.Contains("SignInAsync(new@example.test, 000000, True)", spy.Calls);
    }

    [Fact]
    public void ARefusedAddressShowsTheErrorUntilTheFieldGetsTheFocusAgain()
    {
        Sessions(s => s.Replace[nameof(ISessionService.RequestCodeAsync)] = _ => Task.FromResult(Result.Fail("Validation.Email.Invalid")));
        var cut = Render<EmailCode>();
        cut.Find("input[name=email]").Input("hunter@example.test");

        cut.Find("form").Submit();

        Assert.Equal(T("Validation.Email.Invalid"), cut.Find("div.su-login-error").TextContent);
        Assert.NotEmpty(cut.FindAll("input[name=email]")); // still the first step
        cut.Find("input[name=email]").Focus();
        Assert.Empty(cut.FindAll("div.su-login-error"));
    }

    [Fact]
    public void AWrongCodeShowsTheErrorAndStaysOnTheCodeStep()
    {
        var done = 0;
        Sessions(s => s.Replace[nameof(ISessionService.SignInAsync)] = _ => Task.FromResult(Result.Fail("Validation.Code.Invalid")));
        var cut = Render<EmailCode>(p => p.Add(c => c.Done, () => done++));
        cut.Find("input[name=email]").Input("hunter@example.test");
        cut.Find("form").Submit();
        cut.Find("input[name=code]").Input("123456");

        cut.Find("form").Submit();

        Assert.Equal(T("Validation.Code.Invalid"), cut.Find("div.su-login-error").TextContent);
        Assert.NotEmpty(cut.FindAll("input[name=code]"));
        Assert.Equal(0, done);
    }

    [Fact]
    public void BackReturnsToTheAddressStepAndForgetsTheCode()
    {
        Sessions();
        var cut = Render<EmailCode>();
        cut.Find("input[name=email]").Input("hunter@example.test");
        cut.Find("form").Submit();
        cut.Find("input[name=code]").Input("123456");

        cut.Find("a.su-link").Click();

        Assert.Equal("hunter@example.test", cut.Find("input[name=email]").GetAttribute("value"));
        cut.Find("form").Submit();
        Assert.Equal("", cut.Find("input[name=code]").GetAttribute("value") ?? "");
    }

    [Fact]
    public void TheDialogSaysTheAddressIsRequiredOnlyAfterAnEmptySubmitAndShowsItsCancel()
    {
        var spy = Sessions();
        var cut = Render<EmailCode>(p => p.Add(c => c.Dialog, true).Add(c => c.Cancel, (RenderFragment)(b => b.AddMarkupContent(0, "<button type='button' id='cancel'>Cancel</button>"))));
        Assert.Empty(cut.FindAll("span.su-required"));
        Assert.Contains("medium", cut.Find("button[type=submit]").ClassList);
        Assert.Single(cut.FindAll("#cancel"));

        cut.Find("form").Submit();

        Assert.Equal(T("Dialog.EmailRequired"), cut.Find("span.su-required").TextContent);
        Assert.DoesNotContain(spy.Calls, c => c.StartsWith("RequestCodeAsync"));
    }

    [Fact]
    public void WithTheBrowserSignInThereIsOneSteamButtonThatWaitsAndCanBeCancelled()
    {
        var wait = new TaskCompletionSource<Result>();
        var spy = Sessions(s =>
        {
            s.Replace["get_" + nameof(ISessionService.BrowserSignIn)] = _ => true;
            s.Replace[nameof(ISessionService.SignInWithBrowserAsync)] = _ => wait.Task;
            s.Replace[nameof(ISessionService.CancelBrowserSignIn)] = _ => null;
        });
        var done = 0;
        var cut = Render<EmailCode>(p => p.Add(c => c.Done, () => done++));
        Assert.Empty(cut.FindAll("input"));
        Assert.Equal(T("Signin.Steam"), cut.Find("button[type=submit]").TextContent);

        cut.Find("form").Submit();

        Assert.Equal(T("Signin.Link"), cut.Find("p.su-hint").TextContent);
        Assert.True(cut.Find("button[type=submit]").HasAttribute("disabled"));
        cut.Find("form").Submit(); // a second click while the browser is open does nothing
        Assert.Equal(1, spy.Calls.Count(c => c.StartsWith("SignInWithBrowserAsync")));
        cut.Find("button[type=button]").Click();
        Assert.Contains("CancelBrowserSignIn()", spy.Calls);

        wait.SetResult(new Result(false)); // the cancel ends the wait with no message
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("p.su-hint")));
        Assert.Empty(cut.FindAll("div.su-login-error"));
        Assert.Equal(0, done);
    }

    // #1546: a browser that does not open must not leave the player waiting with no way on
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWaitingBrowserSignInShowsTheAddressWithACopyButtonAndSaysAtOnceWhenTheBrowserDidNotOpen(bool openFailed)
    {
        const string Address = "https://server.example/auth/app/start?challenge=c&port=5&state=s";
        var shell = JSInterop.SetupModule("./_content/Resurgence.Ui/shell.js");
        shell.Mode = JSRuntimeMode.Loose;
        shell.SetupVoid("copy", _ => true).SetVoidResult();
        Sessions(s =>
        {
            s.Replace["get_" + nameof(ISessionService.BrowserSignIn)] = _ => true;
            s.Replace["get_" + nameof(ISessionService.BrowserSignInUrl)] = _ => Address;
            s.Replace["get_" + nameof(ISessionService.BrowserOpenFailed)] = _ => openFailed;
            s.Replace[nameof(ISessionService.SignInWithBrowserAsync)] = _ => new TaskCompletionSource<Result>().Task;
        });
        var cut = Render<EmailCode>();
        Assert.Empty(cut.FindAll("input.su-address"));

        cut.Find("form").Submit();

        Assert.Equal(Address, cut.Find("input.su-address").GetAttribute("value"));
        var hints = cut.FindAll("p.su-hint").Select(p => p.TextContent);
        Assert.Equal(openFailed ? [T("Signin.LinkNotOpened")] : [T("Signin.Link"), T("Signin.LinkCopy")], hints);
        cut.Find("button.su-copy").Click();
        Assert.Equal(Address, Assert.Single(shell.Invocations["copy"]).Arguments.Single());
        Assert.Equal(T("Referral.Copied"), cut.Find("button.su-copy").TextContent);
    }

    [Fact]
    public void ABrowserSignInThatFailsShowsItsErrorAndOneThatSucceedsIsDone()
    {
        var answer = Result.Fail("Signin.LinkFailed");
        Sessions(s =>
        {
            s.Replace["get_" + nameof(ISessionService.BrowserSignIn)] = _ => true;
            s.Replace[nameof(ISessionService.SignInWithBrowserAsync)] = _ => Task.FromResult(answer);
        });
        var done = 0;
        var cut = Render<EmailCode>(p => p.Add(c => c.Done, () => done++));

        cut.Find("form").Submit();
        Assert.Equal(T("Signin.LinkFailed"), cut.Find("div.su-login-error").TextContent);
        Assert.Equal(0, done);

        answer = Result.Success;
        cut.Find("form").Submit();
        Assert.Equal(1, done);
        Assert.Empty(cut.FindAll("div.su-login-error"));
    }

    [Fact]
    public async Task LeavingWhileTheBrowserWaitsEndsTheWait()
    {
        var spy = Sessions(s =>
        {
            s.Replace["get_" + nameof(ISessionService.BrowserSignIn)] = _ => true;
            s.Replace[nameof(ISessionService.SignInWithBrowserAsync)] = _ => new TaskCompletionSource<Result>().Task;
            s.Replace[nameof(ISessionService.CancelBrowserSignIn)] = _ => null;
        });
        var cut = Render<EmailCode>();
        cut.Find("form").Submit();

        await DisposeComponentsAsync();

        Assert.Contains("CancelBrowserSignIn()", spy.Calls);
    }
}
