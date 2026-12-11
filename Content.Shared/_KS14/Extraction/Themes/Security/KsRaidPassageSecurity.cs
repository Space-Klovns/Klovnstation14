using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Security;

/// <summary>
///     The tesla gates of a zone, every one of them <see cref="Gate"/>: in its throats (single tiles of passage between
///         walls, outside every room: <see cref="Chance"/>, <see cref="MaxPerZone"/>), in a row across its straight
///         hallways (<see cref="Rows"/>), on the tile just inside a room's door (<see cref="Doorways"/>), and across its
///         belt gate rooms (<see cref="CheckpointChance"/>). None is ever placed where it would leave an insertion with
///         no gate-free walk to an extraction.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidPassageSecurity
{
    [DataField(required: true)]
    public EntProtoId Gate;

    /// <summary>
    ///     The chance, 0 to 1, that a fitting throat gets a gate.
    /// </summary>
    [DataField]
    public float Chance = 0.5f;

    /// <summary>
    ///     The most gates one zone gets in its passages.
    /// </summary>
    [DataField]
    public int MaxPerZone = 3;

    /// <summary>
    ///     Gates stand at least this many tiles apart (the larger of the two axes), and from every other fixture and
    ///         the power plant.
    /// </summary>
    [DataField]
    public int MinSpacing = 6;

    /// <summary>
    ///     Every gate is at least this many steps by foot from every insertion.
    /// </summary>
    [DataField]
    public int SafeDistance = 12;

    /// <summary>
    ///     Rows across straight hallways per group: a gate on each tile of a cross-section exactly
    ///         <see cref="RowWidth"/> wide, wall to wall.
    /// </summary>
    /// <example>
    ///     <code>
    ///     rows: { min: 1, max: 2 }
    ///     </code>
    /// </example>
    [DataField]
    public KsRaidGateCount Rows = new();

    /// <summary>
    ///     The width of hallway a row spans. A checkpoint across a belt gate room may be up to two wider.
    /// </summary>
    [DataField]
    public int RowWidth = 3;

    /// <summary>
    ///     How many cross-sections on each side of a row, along the hallway, must be as straight as the row's own, so
    ///         no row stands at a turn or the mouth of a junction.
    /// </summary>
    [DataField]
    public int RowMargin = 2;

    /// <summary>
    ///     Doorway gates per group: one gate on the room tile just inside a door that opens onto a corridor. Never in a
    ///         gate room, a connector room, the generator room or the plant's room.
    /// </summary>
    [DataField]
    public KsRaidGateCount Doorways = new();

    /// <summary>
    ///     For a zone with belt gate rooms: the chance, 0 to 1, that each is a checkpoint, a row of gates across the room
    ///         from wall to wall (or, where furniture leaves no free row, one gate just inside its outer door). 0 draws
    ///         nothing.
    /// </summary>
    [DataField]
    public float CheckpointChance;

    /// <summary>
    ///     A hazard light mounted on the nearest free wall tile within two of each gate site (every checkpoint, row,
    ///         throat gate and doorway gate); null places none. It is switched on and fed by the power bus, so it goes
    ///         out with the plant. Drawn from no random stream.
    /// </summary>
    [DataField]
    public EntProtoId? HazardLight;

    /// <summary>
    ///     Whether <see cref="HazardLight"/> is hung on both sides a gate is approached from (one up the passage, one
    ///         down it) instead of one by the gate.
    /// </summary>
    [DataField]
    public bool HazardLightBothSides;
}
