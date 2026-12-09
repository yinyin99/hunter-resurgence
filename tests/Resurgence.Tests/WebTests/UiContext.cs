using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Ui;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

/// <summary>A bUnit context with the services the pages need, backed by the mocks. A test replaces one registration before its first Render.</summary>
public abstract class UiContext : BunitContext
{
    protected UiContext()
    {
        Services.AddUiLocalization(new Branding()).AddZoneCascade();
        Services.AddMockServices();
        Services.AddSingleton(new HostMode());
        Services.AddSingleton<RunningGame>();
        Services.AddSingleton<ModalService>();
        Services.AddSingleton(new AssetImages(new Dictionary<string, string>()));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    // bUnit's Click, Input and Change start the handler and do not wait for it, and when the renderer is busy (an async handler going on) they only queue it, so the next line may run before it:
    // these run it on the renderer's own thread and return once it has started, so they never meet a render that is on its way (a timer's tick, the end of an async read);
    // an assertion after an async handler waits with WaitForAssertion.
    protected static void Click<T>(IRenderedComponent<T> cut, string selector) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.InvokeAsync(() => cut.Find(selector).Click()).GetAwaiter().GetResult();

    protected static void Input<T>(IRenderedComponent<T> cut, string selector, string value) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.InvokeAsync(() => cut.Find(selector).Input(value)).GetAwaiter().GetResult();

    protected static void Change<T>(IRenderedComponent<T> cut, string selector, object value) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.InvokeAsync(() => cut.Find(selector).Change(value)).GetAwaiter().GetResult();
}
