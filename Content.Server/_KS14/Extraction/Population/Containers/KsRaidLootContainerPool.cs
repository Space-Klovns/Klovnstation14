using Content.Shared._KS14.Extraction.Themes.Loot;

namespace Content.Server._KS14.Extraction.Population.Containers;

/// <summary>
///     Which kind of container <see cref="KsRaidLootContainer"/> is, which is how the zone's weights tell them apart.
/// </summary>
public enum KsRaidLootContainerKind : byte
{
    /// <summary>A locker, crate or closet: <c>EntityStorageComponent</c>.</summary>
    EntityStorage,

    /// <summary>A cabinet, desk or box with a grid: <c>StorageComponent</c>.</summary>
    Storage,
}

public readonly record struct KsRaidLootContainer(EntityUid Uid, KsRaidLootContainerKind Kind);

/// <summary>
///     The containers of one place (a room) that may still take loot, and how many items each was given. State only;
///         <see cref="KsRaidLootContainerSystem"/> fills and reads it.
/// </summary>
public sealed class KsRaidLootContainerPool(KsRaidLootContainers settings)
{
    /// <summary>
    ///     The zone's rules for what goes into these containers.
    /// </summary>
    public readonly KsRaidLootContainers Settings = settings;

    public readonly List<KsRaidLootContainer> Containers = new();

    /// <summary>
    ///     Items the population put into each container, for <c>MaxItemsPerContainer</c>.
    /// </summary>
    public readonly Dictionary<EntityUid, int> Filled = new();
}
