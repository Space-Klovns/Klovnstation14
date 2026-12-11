using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Loot;

/// <summary>
///     Part of a zone's loot goes into containers instead of onto the floor (<see cref="KsRaidZone.LootContainers"/>):
///         the lockers, crates and closets already in its rooms (entity storage), the cabinets and desks (storage), and
///         the ones the theme adds itself. Null on a zone: all of its loot lies on the floor.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidLootContainers
{
    /// <summary>
    ///     The chance that a loot spawn goes into a container, when its room has one to take it. A spawn that finds no
    ///         container that takes it lies on the floor, as it always did.
    /// </summary>
    [DataField]
    public float Share;

    /// <summary>
    ///     The relative odds of a locker, crate or closet (<c>EntityStorageComponent</c>) against the other kind.
    /// </summary>
    [DataField]
    public float EntityStorageWeight = 1f;

    /// <summary>
    ///     The relative odds of a cabinet, desk or other <c>StorageComponent</c> entity against the other kind.
    /// </summary>
    [DataField]
    public float StorageWeight = 1f;

    /// <summary>
    ///     The most loot items one container takes from the population, whatever its own room for more.
    /// </summary>
    [DataField]
    public int MaxItemsPerContainer = 3;

    /// <summary>
    ///     Containers the theme puts in the zone's rooms before the loot is rolled, for rooms whose template has few.
    ///         They take loot like any other container. Empty: none.
    /// </summary>
    [DataField]
    public List<KsRaidGeneratedContainer> Generated = new();
}

/// <summary>
///     A container the theme adds to a room of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidGeneratedContainer
{
    /// <summary>
    ///     Not locked, not an item and not a machine: a container that is not fit to take loot is never filled.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Prototype;

    /// <summary>
    ///     The chance, per room that takes loot, that one is put there on a free tile.
    /// </summary>
    [DataField]
    public float ChancePerRoom = 0.25f;
}
