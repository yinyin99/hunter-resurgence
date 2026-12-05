using Microsoft.Extensions.Localization;

namespace Resurgence.Ui;

/// <summary>The tabs the missions pages share: the daily and the regular missions, what the regular ones need, and the ammunition each animal permits.</summary>
public static class MissionTabs
{
    public static IReadOnlyList<(string Label, string Href)> Of(IStringLocalizer l) =>
        [(l["Mis.Daily"], "/missions/daily"), (l["Mis.Regular"], "/missions"), (l["Mis.Items"], "/missions/items"), (l["Mis.Ammo"], "/missions/ammo")];
}
