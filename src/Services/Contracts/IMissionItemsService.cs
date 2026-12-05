namespace Resurgence.Services;

/// <summary>A store item some objective needs. <paramref name="Kind"/> is weapon, ammo or sight; <paramref name="Ems"/> and <paramref name="Gms"/> are today's store prices; <paramref name="Unlimited"/> is an ammunition
/// every player has (the server's unlimited ammunition).</summary>
public sealed record NeedItem(int Id, string Name, string Variant, string Kind, long Ems, long Gms, bool Buyable, bool Unlimited);

/// <summary>One need of an objective: the player needs one of <paramref name="Ids"/> (a weapon's finishes, an ammunition's variants).</summary>
public sealed record Need(string Kind, IReadOnlyList<int> Ids);

public sealed record NeedObjective(int Id, string Title, IReadOnlyList<Need> Needs);

/// <summary>A regular mission with at least one objective that needs an item; <paramref name="Gms"/> and <paramref name="Ems"/> are what it pays.</summary>
public sealed record NeedMission(int Id, string Title, long Gms, long Ems, IReadOnlyList<NeedObjective> Objectives);

public sealed record AmmoItem(int Id, string Name, string Variant);

/// <summary>An animal and the ammunition (<see cref="AmmoItem.Id"/>s) the server permits on it.</summary>
public sealed record AmmoSpecies(int Id, string Name, IReadOnlyList<int> Ammo);

/// <param name="Event">The lists of the animals a running seasonal event possesses (and its creatures), null while none runs.</param>
public sealed record PermittedAmmo(IReadOnlyList<AmmoItem> Ammo, IReadOnlyList<AmmoSpecies> Species, IReadOnlyList<AmmoSpecies>? Event = null, string? EventTitle = null);

public interface IMissionItemsService
{
    /// <summary>The items the regular missions ask for; null when the server could not be read.</summary>
    Task<MissionNeeds?> ItemsAsync();

    /// <summary>The ammunition each animal permits; null when the server could not be read.</summary>
    Task<PermittedAmmo?> AmmoAsync();
}
