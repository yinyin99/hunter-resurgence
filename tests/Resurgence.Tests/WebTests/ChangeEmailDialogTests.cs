using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

public sealed class ChangeEmailDialogTests : UiPageContext
{
    ServiceSpy<ISignupService>? spy;

    void Signup() => Services.AddSingleton(ServiceSpy<ISignupService>.Wrap(new MockSignupService(), out spy));

    [Fact]
    public void TheFieldStartsWithTheCurrentAddressAndSavingItTellsThePageAndThanksThePlayer()
    {
        Signup();
        string? changed = null;
        var cut = Render<ChangeEmailDialog>(p => p.Add(d => d.Changed, a => changed = a));
        cut.WaitForAssertion(() => Assert.Equal("hunter@example.com", cut.Find("input[name=email]").GetAttribute("value")));
        Assert.False(cut.Find("button[type=submit]").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("div.su-alert"));

        cut.Find("input[name=email]").Input("new@example.com");
        cut.Find("form").Submit();

        Assert.Equal("new@example.com", changed);
        Assert.Contains("ChangeEmailAsync(new@example.com)", spy!.Calls);
        Assert.Equal(typeof(MessageDialog), Modal.Type);
        Assert.Equal("none", Modal.Backdrop);
    }

    [Theory]
    [InlineData("", "Dialog.EmailRequired")]
    [InlineData("not-an-address", "Dialog.EmailInvalid")]
    public void ABadAddressShowsItsMessageAndDisablesSaving(string typed, string key)
    {
        Signup();
        var cut = Render<ChangeEmailDialog>();
        cut.WaitForAssertion(() => Assert.NotEqual("", cut.Find("input[name=email]").GetAttribute("value")));

        cut.Find("input[name=email]").Input(typed);

        Assert.Equal(T(key), cut.Find("div.su-alert").TextContent);
        Assert.True(cut.Find("button[type=submit]").HasAttribute("disabled"));
        cut.Find("form").Submit();
        Assert.DoesNotContain(spy!.Calls, c => c.StartsWith("ChangeEmailAsync"));
    }

    [Fact]
    public void AnAddressInUseShowsTheServersAnswerUntilTheNextKey()
    {
        Signup();
        var changed = false;
        var cut = Render<ChangeEmailDialog>(p => p.Add(d => d.Changed, _ => changed = true));
        cut.Find("input[name=email]").Input("taken@example.com");

        cut.Find("form").Submit();

        Assert.Equal(T("Dialog.EmailTaken"), cut.Find("div.su-alert").TextContent);
        Assert.False(changed);
        Assert.NotEqual(typeof(MessageDialog), Modal.Type);
        cut.Find("input[name=email]").Input("other@example.com");
        Assert.Empty(cut.FindAll("div.su-alert"));
    }

    [Fact]
    public void CancelClosesTheDialog()
    {
        Signup();
        Modal.Show<ChangeEmailDialog>();
        var cut = Render<ChangeEmailDialog>();
        cut.Find("button[type=button]").Click();
        Assert.Null(Modal.Type);
    }
}
