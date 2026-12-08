using System.Resources;

namespace Resurgence.Launcher;

/// <summary>The texts of the launcher's own windows and Windows messages: the keys of src/Ui/Strings.resx, in the language the launcher runs in.</summary>
static class Texts
{
    static readonly ResourceManager Rm = new(typeof(Resurgence.Ui.Strings).FullName!, typeof(Resurgence.Ui.Strings).Assembly);

    public static string S(string key) => Rm.GetString(key) ?? throw new KeyNotFoundException("no string " + key);
}
