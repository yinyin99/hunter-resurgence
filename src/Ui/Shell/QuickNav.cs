namespace Resurgence.Ui.Shell;

/// <summary>Whether the page is scrolled past the quick-nav threshold. The bars that show it listen and render themselves: the shell does not render (and so does not set its pages' parameters again) on every crossing.</summary>
public sealed class QuickNav
{
    public bool Past { get; private set; }

    public event Action? Changed;

    public void Set(bool past)
    {
        if (Past == past) return;
        Past = past;
        Changed?.Invoke();
    }
}
