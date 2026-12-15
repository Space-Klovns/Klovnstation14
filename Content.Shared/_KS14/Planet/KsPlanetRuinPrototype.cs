using Content.Shared.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Planet;

/// <summary>
///     A ruin a planet can place. Its spot is chosen and kept clear when the planet is laid out; the ruin itself is only
///         built once someone comes near it.
/// </summary>
[Prototype]
public sealed partial class KsPlanetRuinPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     Tiles kept clear for the ruin, centred on where it is placed. Should cover everything the dungeon builds.
    /// </summary>
    [DataField(required: true)]
    public Vector2i Footprint;

    [DataField(required: true)]
    public ProtoId<DungeonConfigPrototype> Dungeon;

    /// <summary>
    ///     Tiles from the station, centre to centre.
    /// </summary>
    [DataField]
    public int MinStationDistance = 96;

    [DataField]
    public int MaxStationDistance = int.MaxValue;
}
