using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Security;

/// <summary>
///     How each connector room of the core is guarded at its outer door: by a gate on the tile just inside the door,
///         or by a pair of forcefield generators on the two ends of a row of the room, a little way in. A connector
///         that has no row for the pair gets the gate instead.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidConnectorSecurity
{
    /// <summary>
    ///     Stands on the tile inside the outer door, so whoever comes through the door touches it. Never hard.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Gate;

    /// <summary>
    ///     One of a pair facing each other across a row of the room; the field they make is a wall until either is
    ///         switched off. Carries a <c>KsFieldGenerator</c>; the row is no longer than its range.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId ShieldGenerator;

    /// <summary>
    ///     The odds, relative to <see cref="ShieldGeneratorWeight"/>, that a guarded connector gets the gate.
    /// </summary>
    [DataField]
    public float GateWeight = 1f;

    [DataField]
    public float ShieldGeneratorWeight = 1f;

    /// <summary>
    ///     The chance, 0 to 1, that a connector is guarded at all.
    /// </summary>
    [DataField]
    public float Chance = 1f;

    /// <summary>
    ///     How many tiles in from the outer door the row of the forcefield pair is, counting the tile inside the door as
    ///         1; the next rows in are tried if this one has no room for the pair. At least 2, as the gate's tile is 1.
    /// </summary>
    [DataField]
    public int ShieldRowDepth = 2;

    /// <summary>
    ///     The fewest tiles, the generators' two included, a row of the room may have to take the forcefield pair; a
    ///         narrower row is passed over for one further in.
    /// </summary>
    [DataField]
    public int ShieldRowMinLength = 3;

    /// <summary>
    ///     A hazard light on each side of a connector's gate, or of its forcefield pair's row (so one by each approach);
    ///         null places none. Switched on and fed by the power bus.
    /// </summary>
    [DataField]
    public EntProtoId? HazardLight;

    /// <summary>
    ///     Whether <see cref="HazardLight"/> is hung on both sides of the fixture or only one.
    /// </summary>
    [DataField]
    public bool HazardLightBothSides = true;
}
