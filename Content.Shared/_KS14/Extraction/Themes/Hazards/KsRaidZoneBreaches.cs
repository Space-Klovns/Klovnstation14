using Content.Shared.EntityTable;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Hazards;

/// <summary>
///     Compartments breached to the void in each group of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneBreaches
{
    [DataField]
    public int MinPerGroup = 2;

    [DataField]
    public int MaxPerGroup = 3;

    [DataField]
    public float IslandWeight = 1f;

    [DataField]
    public float CutWeight = 1f;

    /// <summary>
    ///     Band width in tiles.
    /// </summary>
    [DataField]
    public int Width = 2;

    [DataField]
    public ProtoId<EntityTablePrototype>? IslandLoot;

    [DataField]
    public int IslandLootRolls = 2;

    [DataField]
    public EntProtoId? DoorSign;

    /// <summary>
    ///     Invisible entity carrying the void area of a breach.
    /// </summary>
    [DataField]
    public EntProtoId? EdgeMarker;

    /// <summary>
    ///     A cut is worth carving only if walking round from one half to the other is at least this many steps.
    /// </summary>
    [DataField]
    public int MinDetour = 12;
}
