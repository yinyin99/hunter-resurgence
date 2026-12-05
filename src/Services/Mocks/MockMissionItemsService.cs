namespace Resurgence.Services.Mocks;

/// <summary>Fictional missions that need fictional items, and permitted ammunition on a few real species (the names of the other mocks' species): enough to try the filters and the owned items of
/// <see cref="MockInventoryService"/> (Test Rifle, Blue, id 0 here too). <paramref name="mock"/> "missionitems:none" is a server that cannot be read, "missionitems:event" has a running event.</summary>
public sealed class MockMissionItemsService(string? mock = null) : IMissionItemsService
{
    static readonly NeedItem[] Items =
    [
        new(0, "Test Rifle", "Blue", "weapon", 1200, 20400, true, false), new(1, "Test Rifle", "Camo", "weapon", 1300, 22100, true, false),
        new(10, "Test Shotgun", "", "weapon", 900, 15300, true, false), new(11, "Test Longbow", "", "weapon", 400, 6800, true, false), new(12, "Test Revolver", "", "weapon", 1000, 17000, true, false),
        new(20, "Test Round", "", "ammo", 30, 510, true, false), new(21, "Test Slug Shells", "", "ammo", 20, 340, true, false), new(22, "Test Tracer Arrows", "", "ammo", 25, 425, true, false),
        new(30, "Test Scope", "", "sight", 300, 5100, true, false), new(31, "Test Dot", "", "sight", 150, 2550, true, false),
    ];

    static NeedObjective Obj(int id, string title, params (string Kind, int[] Ids)[] needs) => new(id, title, [.. needs.Select(n => new Need(n.Kind, n.Ids))]);

    static readonly NeedMission[] Missions =
    [
        new(1, "Test Plains Deer 01", 100, 0, [Obj(0, "Harvest a Test Deer with the Test Rifle", ("weapon", [0, 1])), Obj(1, "Harvest a second Test Deer using Test Round ammunition", ("ammo", [20]))]),
        new(2, "Test Plains Deer 02", 150, 0, [Obj(0, "Harvest a Test Deer with the Test Rifle using Test Round ammunition and a Test Scope", ("weapon", [0, 1]), ("ammo", [20]), ("sight", [30]))]),
        new(3, "Test Boar Hunt", 120, 0, [Obj(0, "Harvest a Test Boar with the Test Shotgun using Test Slug Shells", ("weapon", [10]), ("ammo", [21]))]),
        new(4, "Test Bow Season", 200, 5, [Obj(0, "Harvest a Test Fox with the Test Longbow", ("weapon", [11])), Obj(1, "Harvest a Test Hare using Test Tracer Arrows", ("ammo", [22]))]),
        new(5, "Test Short Range", 90, 0, [Obj(0, "Harvest a Test Deer with the Test Revolver", ("weapon", [12])), Obj(1, "Harvest a Test Fox with the Test Shotgun", ("weapon", [10]))]),
        new(6, "Test Red Dot Trial", 80, 0, [Obj(0, "Harvest a Test Deer with a Test Dot sight", ("sight", [31]))]),
    ];

    static readonly AmmoItem[] Ammo = [.. Items.Where(i => i.Kind == "ammo").Select(i => new AmmoItem(i.Id, i.Name, i.Variant))];

    static AmmoSpecies Row(int id, params int[] ammo) => new(id, Names.Species.First(s => s.Id == id).Name, ammo);

    public Task<MissionNeeds?> ItemsAsync() => Task.FromResult(mock == "missionitems:none" ? null : new MissionNeeds(Missions, Items));

    public Task<PermittedAmmo?> AmmoAsync() => Task.FromResult(mock == "missionitems:none" ? null : new PermittedAmmo(Ammo,
        [Row(0, 20, 22), Row(5, 20, 21), Row(14, 20), Row(17, 22), Row(36, 20, 21), Row(2, 21)],
        mock == "missionitems:event" ? [Row(5, 21), Row(36, 21)] : null, mock == "missionitems:event" ? "Test Event" : null));
}
