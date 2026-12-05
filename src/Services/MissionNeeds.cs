namespace Resurgence.Services;

/// <summary>An item by name: the finishes or variants of one name are one item to the player (<see cref="Items"/>). <paramref name="Ems"/> and <paramref name="Gms"/> are the lowest price of a member the store sells, null when none is sold.</summary>
public sealed record ItemGroup(string Kind, string Name, IReadOnlyList<NeedItem> Items, long? Ems, long? Gms)
{
    public bool Buyable => Gms is not null || Ems is not null;
}

/// <summary>The purchase that unlocks missions: <paramref name="Item"/> is the one finish or variant to buy, <paramref name="Unlocks"/> the missions that become doable with it.</summary>
public sealed record Purchase(NeedItem Item, IReadOnlyList<NeedMission> Unlocks)
{
    public long Gms => Unlocks.Sum(m => m.Gms);
}

/// <summary>The regular missions' item needs, from the server: which missions need which item, what each pays, and, for the items a player owns, which missions are doable and which purchase unlocks the most.
/// An objective needs one of the ids of each of its <see cref="Need"/>s, so a mission is doable when every need of every objective has an owned (or unlimited) item.</summary>
public sealed class MissionNeeds
{
    readonly Dictionary<int, NeedItem> byId;
    readonly Dictionary<(string, string), ItemGroup> groups;

    public MissionNeeds(IReadOnlyList<NeedMission> missions, IReadOnlyList<NeedItem> items)
    {
        Missions = missions;
        byId = items.ToDictionary(i => i.Id);
        groups = items.GroupBy(i => (i.Kind, i.Name)).ToDictionary(g => g.Key, g =>
        {
            var sold = g.Where(i => i.Buyable).ToList();
            return new ItemGroup(g.Key.Kind, g.Key.Name, [.. g.Alphabetical(i => i.Variant)], sold.Count > 0 ? sold.Min(i => i.Ems) : null, sold.Count > 0 ? sold.Min(i => i.Gms) : null);
        });
        Groups = [.. groups.Values.Alphabetical(g => g.Name)];
    }

    public IReadOnlyList<NeedMission> Missions { get; }

    /// <summary>Every item a mission needs, by name.</summary>
    public IReadOnlyList<ItemGroup> Groups { get; }

    IEnumerable<NeedItem> Of(Need n) => n.Ids.Select(i => byId.GetValueOrDefault(i)).OfType<NeedItem>();

    static IEnumerable<Need> Needs(NeedMission m) => m.Objectives.SelectMany(o => o.Needs);

    /// <summary>The items a mission needs, by name, weapons first (then ammunition, sights).</summary>
    public IEnumerable<ItemGroup> GroupsOf(NeedMission mission) =>
        Needs(mission).SelectMany(Of).Select(i => groups[(i.Kind, i.Name)]).Distinct().OrderBy(g => g.Kind switch { "weapon" => 0, "ammo" => 1, _ => 2 }).ThenAlphabetical(g => g.Name);

    /// <summary>The items one need accepts, by name.</summary>
    public IEnumerable<ItemGroup> GroupsOf(Need need) => Of(need).Select(i => groups[(i.Kind, i.Name)]).Distinct().Alphabetical(g => g.Name);

    bool Uses(Need n, ItemGroup g) => Of(n).Any(i => i.Kind == g.Kind && i.Name == g.Name);

    public IEnumerable<NeedMission> MissionsOf(ItemGroup g) => Missions.Where(m => Needs(m).Any(n => Uses(n, g))).Alphabetical(m => m.Title);

    /// <summary>The objectives of <paramref name="mission"/> that need the item.</summary>
    public IEnumerable<NeedObjective> ObjectivesOf(NeedMission mission, ItemGroup g) => mission.Objectives.Where(o => o.Needs.Any(n => Uses(n, g)));

    /// <summary>How many objectives, over all missions, need the item.</summary>
    public int ObjectiveCount(ItemGroup g) => Missions.Sum(m => ObjectivesOf(m, g).Count());

    bool Has(NeedItem i, IReadOnlySet<int> owned) => i.Unlimited || owned.Contains(i.Id);

    public bool Owns(ItemGroup g, IReadOnlySet<int> owned) => g.Items.Any(i => Has(i, owned));

    /// <summary>Whether the player has what every objective of the mission needs.</summary>
    public bool Doable(NeedMission mission, IReadOnlySet<int> owned) => Needs(mission).All(n => Of(n).Any(i => Has(i, owned)));

    /// <summary>The missions the player can do with the items he owns, those in <paramref name="done"/> (already completed) left out.</summary>
    public IReadOnlyList<NeedMission> DoableNow(IReadOnlySet<int> owned, IReadOnlySet<int>? done = null) =>
        [.. Missions.Where(m => done?.Contains(m.Id) != true && Doable(m, owned)).Alphabetical(m => m.Title)];

    /// <summary>The purchases that unlock at least one more mission, best first: most missions, then the most gm$ they pay, then the lowest gm$ price. One entry per item name, its best finish or variant (the one that
    /// unlocks the most, then the cheapest). Only items the store sells and the player does not own; missions in <paramref name="done"/> count for nothing.</summary>
    public IReadOnlyList<Purchase> Best(IReadOnlySet<int> owned, IReadOnlySet<int>? done = null)
    {
        var open = Missions.Where(m => done?.Contains(m.Id) != true && !Doable(m, owned)).ToList();
        Purchase With(NeedItem i)
        {
            var after = new HashSet<int>(owned) { i.Id };
            return new(i, [.. open.Where(m => Doable(m, after))]);
        }
        return [.. groups.Values.Where(g => g.Buyable && !Owns(g, owned))
            .Select(g => g.Items.Where(i => i.Buyable).Select(i => With(i)).MaxBy(p => (p.Unlocks.Count, -p.Item.Gms))!)
            .Where(p => p.Unlocks.Count > 0)
            .OrderByDescending(p => p.Unlocks.Count).ThenByDescending(p => p.Gms).ThenBy(p => p.Item.Gms).ThenBy(p => p.Item.Name, StringComparer.Ordinal)];
    }
}
