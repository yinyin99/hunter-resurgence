using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Resurgence.Web;

namespace Resurgence.Tests.WebTests;

/// <summary>The website's language switch reloads the page by a call that a closed page cuts off without an error (#450); any other failure is logged.</summary>
public sealed class WebLanguageSwitcherTests : UiContext
{
    sealed class Lines : ILogger<WebLanguageSwitcher>
    {
        public List<(LogLevel Level, Exception? Error)> Written { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Written.Add((logLevel, exception));
    }

    WebLanguageSwitcher Make(Lines log)
    {
        var nav = Services.GetRequiredService<BunitNavigationManager>();
        nav.NavigateTo("/help");
        return new WebLanguageSwitcher(nav, Services.GetRequiredService<IJSRuntime>(), log);
    }

    [Fact]
    public void SetReloadsThePageWithTheLanguage()
    {
        JSInterop.SetupVoid("location.assign", _ => true).SetVoidResult();
        var log = new Lines();

        Make(log).Set("fr");

        var call = JSInterop.VerifyInvoke("location.assign");
        Assert.EndsWith("/help?lang=fr", (string)call.Arguments[0]!);
        Assert.Empty(log.Written);
    }

    [Fact]
    public void AClosedPageIsNotLogged()
    {
        JSInterop.SetupVoid("location.assign", _ => true).SetException(new JSDisconnectedException("the circuit is disposed"));
        var log = new Lines();

        Make(log).Set("fr");
        JSInterop.VerifyInvoke("location.assign");

        Assert.Empty(log.Written);
    }

    [Fact]
    public void AnotherFailureIsLoggedNotLost()
    {
        var failure = new JSException("blocked");
        JSInterop.SetupVoid("location.assign", _ => true).SetException(failure);
        var log = new Lines();

        Make(log).Set("fr");

        SpinWait.SpinUntil(() => log.Written.Count > 0, TimeSpan.FromSeconds(5));
        Assert.Equal((LogLevel.Warning, failure), Assert.Single(log.Written));
    }
}
