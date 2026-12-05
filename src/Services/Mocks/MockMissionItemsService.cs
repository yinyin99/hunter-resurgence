namespace Resurgence.Services.Mocks;

/// <summary>Fictional mission packs that need fictional items, and permitted ammunition on a few real species (the names of the other mocks' species): enough to try the item list, the states and the owned items of
/// <see cref="MockInventoryService"/> (Test Rifle, Blue, id 0 here too). <paramref name="mock"/> "missionitems:none" is a server that cannot be read, "missionitems:event" has a running event.</summary>
public sealed class MockMissionItemsService(string? mock = null) : IMissionItemsService
{
    static readonly NeedItem[] Items =
    [
        new(0, "Test Rifle", "Blue", "weapon", 1200, 20400, true, false), new(1, "Test Rifle", "Camo", "weapon", 1300, 22100, true, false), new(7, "Test Carbine", "", "weapon", 800, 13600, true, false),
        new(10, "Test Shotgun", "", "weapon", 900, 15300, true, false), new(11, "Test Longbow", "", "weapon", 400, 6800, true, false), new(12, "Test Revolver", "", "weapon", 1000, 17000, true, false),
        new(13, "Test Pistol", "", "weapon", 600, 10200, true, false), new(14, "Test Muzzleloader", "", "weapon", 700, 11900, true, false),
        new(20, "Test Round", "", "ammo", 30, 510, true, false), new(21, "Test Slug Shells", "", "ammo", 20, 340, true, false), new(22, "Test Tracer Arrows", "", "ammo", 25, 425, true, false),
        new(23, "Test Ball", "", "ammo", 15, 255, true, false), new(30, "Test Scope", "", "sight", 300, 5100, true, false), new(31, "Test Dot", "", "sight", 150, 2550, true, false),
    ];

    static (string Kind, int[] Ids) W(params int[] ids) => ("weapon", ids);

    static (string Kind, int[] Ids) A(params int[] ids) => ("ammo", ids);

    static (string Kind, int[] Ids) S(params int[] ids) => ("sight", ids);

    static NeedMission M(int id, string title, long gms, string reserve, params (string Kind, int[] Ids)[] needs) =>
        new(id, title, gms, 0, reserve.Length > 0 ? [reserve] : [], [new(0, $"Harvest a {title.Split(' ')[1]} animal", [.. needs.Select(n => new Need(n.Kind, n.Ids))])]);

    static readonly NeedPack[] Packs =
    [
        new(1, "Test Deer", [1, 2, 3, 4, 5, 6, 7]), new(2, "Test Boar", [11, 12, 13, 14, 15]), new(3, "Test Fox", [21, 22, 23, 24, 25]), new(4, "Test Duck", [31, 32, 33, 34]), new(5, "Test Bear", [41, 42, 43, 44, 45, 46]),
    ];

    static readonly NeedMission[] Missions =
    [
        M(1, "Test Deer 01", 100, "Reserve 01"), M(2, "Test Deer 02", 200, "Reserve 01", W(0, 1)), M(3, "Test Deer 03", 300, "Reserve 01", W(0, 1), A(20)), M(4, "Test Deer 04", 400, "Reserve 02", W(7, 0, 1)),
        M(5, "Test Deer 05", 600, "Reserve 02", W(0, 1), A(20), S(30)), M(6, "Test Deer 06", 800, "Reserve 02", W(7)), M(7, "Test Deer 07", 1000, "Reserve 02", W(10)),
        M(11, "Test Boar 01", 100, "Reserve 03"), M(12, "Test Boar 02", 200, "Reserve 03", W(10), A(21)), M(13, "Test Boar 03", 300, "Reserve 03", W(10)), M(14, "Test Boar 04", 400, "Reserve 03", W(12)),
        M(15, "Test Boar 05", 600, "Reserve 04", W(12), A(23)),
        M(21, "Test Fox 01", 100, "Reserve 01"), M(22, "Test Fox 02", 200, "Reserve 01", W(11), A(22)), M(23, "Test Fox 03", 300, "Reserve 02", W(11)), M(24, "Test Fox 04", 400, "Reserve 02", S(31)),
        M(25, "Test Fox 05", 600, "Reserve 02", W(13)),
        M(31, "Test Duck 01", 100, "Reserve 04"), M(32, "Test Duck 02", 200, "Reserve 04", W(10)), M(33, "Test Duck 03", 300, "Reserve 04", W(10), A(21)), M(34, "Test Duck 04", 400, "Reserve 04"),
        M(41, "Test Bear 01", 100, "Reserve 05"), M(42, "Test Bear 02", 200, "Reserve 05", W(14), A(23)), M(43, "Test Bear 03", 300, "Reserve 05", W(14)), M(44, "Test Bear 04", 400, "Reserve 05", W(0, 1), S(30)),
        M(45, "Test Bear 05", 600, "Reserve 05", W(7), A(20)), M(46, "Test Bear 06", 800, "Reserve 05"),
    ];

    static readonly AmmoItem[] Ammo =
    [
        new(20, "Test Round", "", "10", "Rifle Ammo"), new(23, "Test Ball", "", "14", "Muzzleloader Ammo"), new(21, "Test Slug Shells", "", "12", "Shotgun Ammo"), new(22, "Test Tracer Arrows", "", "13", "Bow & Crossbow Ammo"),
    ];

    static AmmoSpecies Row(int id, params int[] ammo) => new(id, Names.Species.First(s => s.Id == id).Name, ammo);

    static readonly AmmoReserve[] Reserves =
    [
        new(1, "Reserve 01", [0, 1, 14, 17]), new(2, "Reserve 02", [1, 5, 14, 36]), new(3, "Reserve 03", [5, 36, 2, 17]), new(4, "Reserve 04", [2, 15, 17, 0]),
    ];

    public Task<MissionNeeds?> ItemsAsync() => Task.FromResult(mock == "missionitems:none" ? null : new MissionNeeds(Packs, Missions, Items));

    public Task<PermittedAmmo?> AmmoAsync() => Task.FromResult(mock == "missionitems:none" ? null : new PermittedAmmo(Ammo,
        [Row(0, 20, 22), Row(1, 20, 23), Row(5, 20, 21), Row(14, 20), Row(17, 22), Row(36, 20, 21), Row(2, 21), Row(15, 21, 23)],
        mock == "missionitems:event" ? [Row(5, 21), Row(36, 21)] : null, mock == "missionitems:event" ? "Test Event" : null, Reserves));
}
