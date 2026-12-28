using System.Numerics;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Sensors.Contacts;

/// <summary>Server-side record of one known contact; positional data always holds the freshest knowledge across all sources.</summary>
public sealed class KsContactRecord
{
    public EntityUid TargetGrid;
    public NetEntity TargetNet;

    /// <summary>
    ///     The map this contact was last observed on. Consoles only render contacts for
    ///         their own map; charts of other maps are retained but dormant until you
    ///         return there.
    /// </summary>
    public MapId MapId;

    public Vector2 WorldPosition;
    public Angle Rotation;
    public Vector2 LinearVelocity;
    public bool Static;
    public Box2 LocalBounds;
    public Vector2 LocalCenter;

    /// <summary>Freshest detection time across all sources.</summary>
    public TimeSpan LastSeen;

    /// <summary>
    ///     Server CurTime a sensor last confirmed this contact's spot empty ("look and
    ///         it's gone"). While this is newer than <see cref="LastSeen"/> the record is
    ///         a tombstone: hidden from consoles and never rebroadcast, so a stale datalink
    ///         relay can re-ingest it without resurrecting it or thrashing the pool. A
    ///         genuinely newer sighting (LastSeen advancing past this) revives it.
    ///         <see cref="TimeSpan.MinValue"/> = never confirmed gone.
    /// </summary>
    public TimeSpan ConfirmedGoneAt = TimeSpan.MinValue;

    /// <inheritdoc cref="ConfirmedGoneAt"/>
    public bool IsTombstoned => ConfirmedGoneAt > LastSeen;

    /// <summary>
    ///     Whether this contact was last delivered to consoles as a live track (rather
    ///         than a memory ghost). Liveness is time-derived and decays silently as a
    ///         track ages, so the sensor tick watches this to push a fresh picture the
    ///         moment a contact crosses the live/memory boundary. See
    ///         <see cref="KsContactExpirySystem"/>.
    /// </summary>
    public bool WasLive;

    /// <summary>
    ///     How many sources saw it live as of the last sensor tick. One going stale can change which of them speaks for
    ///         the contact, just as silently as <see cref="WasLive"/>.
    /// </summary>
    public int LiveSources;

    /// <summary>
    ///     Per-origin-sensor knowledge, keyed by the origin sensor entity: the provenance
    ///         key that makes relay dedup work. Values are immutable: replace entries,
    ///         never mutate them.
    /// </summary>
    public Dictionary<EntityUid, KsSourceRecord> Sources = new();

    /// <summary>
    ///     Last-known value of each STICKY readout
    ///         (<see cref="KsSensorIntelPrototype.Sticky"/>), never cleared until a fresher
    ///         detection overwrites the same field, so an IRST-only re-acquisition
    ///         (reporting just heat) keeps mass/size/top-speed an earlier visual pass
    ///         learned. Rides the datalink with the record; non-sticky readouts are never
    ///         stored here and come straight from the current sources.
    /// </summary>
    public Dictionary<ProtoId<KsSensorIntelPrototype>, KsKnownIntel> KnownIntel = new();

    /// <summary>
    ///     The measuring grid this contact's bearing strobe is pinned to, once one has
    ///         been shown. A still-Bearing contact never shows another grid's centreline:
    ///         two true rays from distinct origins, even across time, intersect at a static
    ///         target's withheld position, sidestepping the triangulation baseline gate.
    ///         Released (nulled) when the contact's snapshot goes Exact; local pool state,
    ///         never relayed (ingest ignores it).
    /// </summary>
    public NetEntity? StrobeGrid;

    /// <summary>Last-known name, sticky like <see cref="KnownIntel"/> so an IRST-only track keeps a name an earlier visual pass resolved.</summary>
    public string? KnownName;

    /// <summary>When <see cref="KnownName"/> was learned, so only a newer sighting replaces it.</summary>
    public TimeSpan KnownNameSeen = TimeSpan.MinValue;

    /// <summary>
    ///     The emitter designation ("E-004") assigned when an emitter-class source (ELINT,
    ///         jammer classification) first heard this contact, null until then. Rides the
    ///         datalink with the record; on an ingest conflict the earlier
    ///         <see cref="FirstSeen"/> wins (tie: lower <see cref="DesignatedBy"/>), so a
    ///         linked fleet converges on one label.
    /// </summary>
    public string? Designation;

    /// <summary>Server time the winning designation was assigned, the conflict-resolution key.</summary>
    public TimeSpan FirstSeen;

    /// <summary>
    ///     The grid whose pool assigned the designation. Tie-breaker when two grids
    ///         designate the same emitter at the same instant; the TARGET entity is
    ///         identical on both sides of a relay conflict, so it could never break the tie.
    /// </summary>
    public NetEntity DesignatedBy;

    /// <summary>
    ///     Whether this contact counted as a live emitter track (any live emitter-class
    ///         source) on the last expiry pass. Edge-detected there to feed the pool's
    ///         emission log; local pool state, never relayed.
    /// </summary>
    public bool WasEmitterLive;

    public KsContactRecord Clone()
    {
        var clone = (KsContactRecord)MemberwiseClone();
        clone.Sources = new Dictionary<EntityUid, KsSourceRecord>(Sources);
        clone.KnownIntel = new Dictionary<ProtoId<KsSensorIntelPrototype>, KsKnownIntel>(KnownIntel);
        return clone;
    }
}

/// <summary>One sticky readout's last-known value and the server time it was observed.</summary>
public readonly record struct KsKnownIntel(KsIntelReadout Value, TimeSpan Seen);
