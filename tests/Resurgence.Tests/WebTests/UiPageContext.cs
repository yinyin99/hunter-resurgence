using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Resurgence.Ui;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

/// <summary>A <see cref="UiContext"/> with the shortcuts the page tests share: a text in the current language, the shell's modal and the navigation.</summary>
public abstract class UiPageContext : UiContext
{
    /// <summary>The resx text of <paramref name="key"/> with its holes filled, as the page draws it.</summary>
    protected string T(string key, params object[] args) => Services.GetRequiredService<IStringLocalizer<Strings>>()[key, args].Value;

    protected ModalService Modal => Services.GetRequiredService<ModalService>();

    protected BunitNavigationManager Nav => Services.GetRequiredService<BunitNavigationManager>();

    /// <summary>The text an alert dialog was opened with (null when another dialog or none is open).</summary>
    protected string? AlertText => Modal.Type == typeof(AlertDialog) ? (string?)Modal.Parameters!["Text"] : null;

    // bUnit's Click, Input and Change start the handler and do not wait for it: they run on the renderer's own thread, so they never meet a render that is on its way
    // (a timer's tick, the end of an async read); an assertion after an async handler waits with WaitForAssertion.
    protected static void Click<T>(IRenderedComponent<T> cut, string selector) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.InvokeAsync(() => cut.Find(selector).Click()).GetAwaiter().GetResult();

    protected static void Input<T>(IRenderedComponent<T> cut, string selector, string value) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.InvokeAsync(() => cut.Find(selector).Input(value)).GetAwaiter().GetResult();

    protected static void Change<T>(IRenderedComponent<T> cut, string selector, object value) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.InvokeAsync(() => cut.Find(selector).Change(value)).GetAwaiter().GetResult();
}
