using System.Numerics;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Sensors.Contacts;

/// <summary>
///     What one origin sensor knows about a contact. Immutable once created (clone-with
///         instead of mutating) so pool snapshots can share references.
/// </summary>
public sealed record KsSourceRecord
{
    public EntityUid Sensor;
    public NetEntity SensorNet;
    public KsSensorName SensorName;
    public NetEntity SourceGridNet;
    /// <summary>Null when that ship keeps its name from the network (<see cref="KsDatalinkTransmitterComponent.RevealName"/>).</summary>
    public string? SourceGridName;

    /// <summary>Datalink hops from the origin sensor to this pool's grid. 0 = own sensor.</summary>
    public int Hops;

    public TimeSpan LastSeen;
    public KsContactRenderMode RenderMode;

    /// <summary>
    ///     This source's own view of the target's motion, already gated by its sensor's
    ///         <see cref="KsSensorComponent.RevealVelocity"/> (zero when it hides heading).
    ///         Per-source rather than on the record for the same reason as
    ///         <see cref="RenderMode"/>: two sensors tracking one grid in the same tick can
    ///         disagree about how much they reveal, and the record keeps only the freshest
    ///         write, so a hiding source (ELINT) would otherwise erase motion a revealing
    ///         one (IRST) legitimately earned. The console reads the winning source's copy.
    /// </summary>
    public Vector2 LinearVelocity;

    /// <summary>The kind of sensor this source is, driving the contact's confidence tier / colour.</summary>
    public KsSensorType Type;

    /// <summary>
    ///     How well this source resolves the target's position:
    ///         <c>detection.QualityOverride ?? sensor.ResolvesPosition</c> at sweep time.
    ///         Relays carry it verbatim, so an ally's bearing track never arrives as an
    ///         exact fix and never downgrades one (the snapshot takes the winning source's
    ///         quality, live sources first).
    /// </summary>
    public KsPositionQuality Quality = KsPositionQuality.Exact;

    /// <summary>
    ///     Where this source measured its bearing FROM (the sensor mount's world position
    ///         at measurement time). Stored at sweep time rather than recomputed at
    ///         snapshot build: a ghost's strobe must stay frozen at the last measurement,
    ///         or a moving viewer would receive a family of rays through the withheld
    ///         last-known point and could intersect them client-side. Only meaningful when
    ///         <see cref="Quality"/> is Bearing.
    /// </summary>
    public Vector2 BearingOrigin;

    /// <summary>
    ///     The measured direction from <see cref="BearingOrigin"/> toward the target's true
    ///         position: a mathematical direction angle (atan2 of the world delta). Frozen
    ///         with the origin, see there.
    /// </summary>
    public Angle Bearing;

    /// <summary>Display wedge half-width in degrees, copied from the measuring sensor.</summary>
    public float BearingAccuracy;

    /// <summary>
    ///     Relative strength of the heard emission in (0, 1], measured at sweep time
    ///         (distance into the emission's reach) and frozen with the bearing, like
    ///         <see cref="BearingOrigin"/>. 1 for non-emission bearings.
    /// </summary>
    public float SignalStrength = 1f;

    /// <summary>
    ///     This sensor's PREVIOUS bearing measurement of the contact, rolled forward at
    ///         sweep time so the snapshot builder can classify the bearing's drift rate
    ///         (STABLE / DRIFTING) without the pipeline keeping full history. Only
    ///         meaningful when <see cref="PrevBearingAt"/> is set.
    /// </summary>
    public Angle PrevBearing;

    /// <summary>When <see cref="PrevBearing"/> was measured. <see cref="TimeSpan.MinValue"/> = no history yet.</summary>
    public TimeSpan PrevBearingAt = TimeSpan.MinValue;

    /// <summary>
    ///     The measuring sensor's triangulation threshold in degrees (0 = never), copied at
    ///         sweep time so a relayed source keeps its sensor's capability without the
    ///         receiving pool touching the remote entity.
    /// </summary>
    public float TriangulateMinBaseline;

    public string? Name;
    public Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>? Intel;

    /// <summary>The heard emission's frequency band, when this source located an emitter (identification intel).</summary>
    public ProtoId<KsEmitterBandPrototype>? Band;

    /// <summary>The heard emission's pattern over time, alongside <see cref="Band"/>.</summary>
    public KsEmissionPattern? Pattern;
}
