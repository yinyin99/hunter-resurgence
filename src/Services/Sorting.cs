using System.Globalization;

namespace Resurgence.Services;

/// <summary>
/// The one order of every list of animals, weapons and ammunition a player browses: A to Z by the name shown, in the language it is shown in (the current UI culture), upper and lower case alike.
/// The key is the shown name (<c>L.Term(...)</c> for a species); an equal name keeps its place (the sort is stable). It lives here, not in <c>Resurgence.Ui</c>, because the store pages
/// are cut into pages by the service, which has to sort before it cuts. The website and the launcher set the current culture and the UI culture alike.
/// </summary>
public static class Sorting
{
    static StringComparer Comparer => StringComparer.Create(CultureInfo.CurrentUICulture, ignoreCase: true);

    public static IOrderedEnumerable<T> Alphabetical<T>(this IEnumerable<T> source, Func<T, string> name) => source.OrderBy(name, Comparer);

    public static IOrderedEnumerable<T> ThenAlphabetical<T>(this IOrderedEnumerable<T> source, Func<T, string> name) => source.ThenBy(name, Comparer);
}
