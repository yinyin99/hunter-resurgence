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

    /// <summary>Runs <paramref name="assertion"/> until it passes: for something that happens with no render of the component to wake a bUnit wait.</summary>
    protected static async Task Eventually(Action assertion, int milliseconds = 8000)
    {
        for (var waited = 0; ; waited += 20)
        {
            try { assertion(); return; }
            catch (Xunit.Sdk.XunitException) when (waited < milliseconds) { await Task.Delay(20); }
        }
    }
}
