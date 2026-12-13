using Content.Shared.EntityTable;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Hazards;

/// <summary>
///     Compartments breached to the void in each group of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneBreaches : KsRaidPerGroupSettings
{
    public KsRaidZoneBreaches()
    {
        MinPerGroup = 2;
        MaxPerGroup = 3;
    }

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
    ///     Invisible entity carrying the void area of a breach. It must carry the server-only
    ///         <c>NpcTileDangerComponent</c>, which is why this is not an <c>EntProtoId&lt;T&gt;</c>.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId EdgeMarker;

    /// <summary>
    ///     A cut is worth carving only if walking round from one half to the other is at least this many steps.
    /// </summary>
    [DataField]
    public int MinDetour = 12;

    /// <summary>
    ///     Islands only: the least rows an island reaches back from the band, so it is a strip rather than a nook.
    /// </summary>
    [DataField]
    public int MinIslandRows = 2;

    /// <summary>
    ///     Islands only: the most rows an island reaches back from the band.
    /// </summary>
    [DataField]
    public int MaxIslandRows = 6;

    /// <summary>
    ///     Islands only: the least tiles of an island, so the loot has somewhere to lie.
    /// </summary>
    [DataField]
    public int MinIslandTiles = 6;

    /// <summary>
    ///     The least a band spans along its rows.
    /// </summary>
    [DataField]
    public int MinBandLength = 3;

    /// <summary>
    ///     What is taken out: a straight band of <see cref="Width"/> rows, or a fissure that wanders across the room.
    /// </summary>
    [DataField]
    public KsRaidBreachShape Shape = KsRaidBreachShape.Band;

    /// <summary>
    ///     Fissures only: the least the fissure is across, in tiles, away from its tapered ends.
    /// </summary>
    [DataField]
    public int FissureMinWidth = 1;

    /// <summary>
    ///     Fissures only: the most the fissure is across, in tiles, unless it is a large one.
    /// </summary>
    [DataField]
    public int FissureMaxWidth = 3;

    /// <summary>
    ///     Fissures only: the chance, per tile along it, that the fissure's middle steps a row aside.
    /// </summary>
    [DataField]
    public float Meander = 0.35f;

    /// <summary>
    ///     Fissures only: the chance that a fissure is a large one, up to <see cref="LargeMaxWidth"/> across.
    /// </summary>
    [DataField]
    public float LargeChance;

    /// <summary>
    ///     Fissures only: the chance, per tile along it away from its ends, that one side of the fissure alone steps a
    ///         row in or out, so its two sides never run parallel for long. Above zero, a fissure at least four tiles long
    ///         across at least three rows always gets one such notch, however short it is. Zero (the default): none.
    /// </summary>
    [DataField]
    public float Ragged;

    [DataField]
    public int LargeMaxWidth = 5;

    /// <summary>
    ///     Fissures only: how many fissures are drawn along each axis of a room to choose among.
    /// </summary>
    [DataField]
    public int ShapesPerAxis = 6;

    /// <summary>
    ///     Fissures only: each end of a fissure also takes out the wall tile in line with it, where nothing but void and
    ///         wall lies beyond, so the crack runs on out of the room. Never where it would open onto anything walkable.
    /// </summary>
    [DataField]
    public bool WallBites;

    /// <summary>
    ///     The floor left beside a hole is re-tiled with one of these, by weight, at <see cref="EdgeChance"/> a tile.
    /// </summary>
    [DataField]
    public List<KsRaidWeightedTile> EdgeTiles = new();

    [DataField]
    public float EdgeChance;

    /// <summary>
    ///     A hazard light mounted on the nearest free wall tile within two of the outside of each breached compartment's door; null
    ///         places none. It is switched on and fed by the power bus, so it goes out with the plant. Drawn from no random
    ///         stream.
    /// </summary>
    [DataField]
    public EntProtoId? HazardLight;
}
