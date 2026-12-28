using System.Numerics;
using Content.Shared._KS14.Sensors;
using Robust.Shared.Map;

namespace Content.Server._KS14.Sensors.Contacts;

/// <summary>
///     Everything a grid knows through the sensor framework: its own sensors plus
///         anything ingested over datalink. Server-only: clients get per-console
///         snapshots via NavInterfaceState.KsSensorNav and never learn about
///         undetected grids. Added on demand by <see cref="KsContactPoolSystem"/>; every
///         console on the grid reading this pool is the automatic internal datalink.
/// </summary>
[RegisterComponent]
[Access(typeof(KsContactPoolSystem), typeof(KsContactExpirySystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsSensorContactPoolComponent : Component
{
    [ViewVariables]
    public Dictionary<EntityUid, KsContactRecord> Contacts = new();

    /// <summary>Set when the pool's contents change, cleared after console pushes so quiet grids generate no UI traffic.</summary>
    [ViewVariables]
    public bool Changed;

    /// <summary>
    ///     The grid's emission log, oldest first, capped by the emission-log CVar. Fed by
    ///         this pool's own contact transitions (an emitter-class track appearing or
    ///         going silent) and the grid's own jam state edges, never by the global
    ///         emission registry, which would leak emitters the grid has not actually heard.
    /// </summary>
    [ViewVariables]
    public List<KsEmissionLogEntry> EmissionLog = new();

    /// <summary>
    ///     Aboard life-sign offsets by tracked grid (centre-of-mass-relative, local).
    ///         Sweep scratch, wiped every tick: never expired, never relayed.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, List<Vector2>> LifeSigns = new();

    /// <summary>Free-floating life signs this sweep, keyed by creature (dedupes co-mounted IRSTs); values are world positions. Sweep scratch like <see cref="LifeSigns"/>.</summary>
    [ViewVariables]
    public Dictionary<EntityUid, Vector2> LifeSignFloaters = new();

    /// <summary>
    ///     Map the scratch was swept on: a console refresh can land between a mid-tick
    ///         map change (FTL) and the next sweep's wipe. Mirrors <see cref="KsContactRecord.MapId"/>.
    /// </summary>
    [ViewVariables]
    public MapId LifeSignsMapId = MapId.Nullspace;
}
