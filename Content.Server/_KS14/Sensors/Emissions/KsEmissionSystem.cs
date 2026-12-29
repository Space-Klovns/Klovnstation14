using System.Numerics;
using Content.Server._KS14.Sensors.Consoles;
using Content.Server._KS14.Sensors.Contacts;
using Content.Shared._KS14.Sensors;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Server._KS14.Sensors.Emissions;

/// <summary>
///     The active emitters, radars and jammers: their switches, which of them emit this tick, and which radars are jammed
///         by that.
/// </summary>
public sealed partial class KsEmissionSystem : KsSharedSensorSystem
{
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private KsSensorSystem _sensors = default!;
    [Dependency] private KsSensorConsoleSystem _consoles = default!;
    [Dependency] private KsContactPoolSystem _contactPools = default!;

    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private readonly List<KsRadarEmission> _radarEmissions = new();
    private readonly List<KsJammerEmission> _jammerEmissions = new();

    /// <summary>Grids running any active emitter (radar or jammer): ELINT on these is self-blinded.</summary>
    private readonly HashSet<EntityUid> _emittingGrids = new();

    /// <summary>Grids running an operational radar this tick. Their jammers are suppressed: radar wins the radar/jammer mutual-exclusion tie.</summary>
    private readonly HashSet<EntityUid> _radarEmittingGrids = new();

    /// <summary>Radars jammed this tick, and by whom (for the home-on-jam return).</summary>
    private readonly Dictionary<EntityUid, KsJamState> _jammedRadars = new();

    /// <summary>Radars jammed last tick, to detect the un-jammed -> jammed rising edge.</summary>
    private readonly HashSet<EntityUid> _wasJammedRadars = new();

    /// <summary>Radars that became jammed THIS tick: they emit one home-on-jam return, then go dark.</summary>
    private readonly HashSet<EntityUid> _newlyJammedRadars = new();

    /// <summary>Grids with at least one jammed radar: drives the console "JAMMED" indicator.</summary>
    private readonly HashSet<EntityUid> _jammedGrids = new();

    /// <summary>Last tick's <see cref="_jammedGrids"/>, so any change of it reaches the log and the consoles.</summary>
    private readonly HashSet<EntityUid> _prevJammedGrids = new();

    /// <summary>Last tick's <see cref="_emittingGrids"/>: the ESM deaf chip keys on this set, so its edges must force a push too.</summary>
    private readonly HashSet<EntityUid> _prevEmittingGrids = new();

    /// <summary>Last tick's <see cref="_radarEmittingGrids"/>: one going silent lets a jammer left on beside it start, and the reverse.</summary>
    private readonly HashSet<EntityUid> _prevRadarEmittingGrids = new();

    public IReadOnlyList<KsRadarEmission> RadarEmissions => _radarEmissions;
    public IReadOnlyList<KsJammerEmission> JammerEmissions => _jammerEmissions;

    /// <summary>Whether any active emitter (radar or jammer) sits on the grid, so its ELINT is deaf.</summary>
    public bool IsGridEmitting(EntityUid grid) => _emittingGrids.Contains(grid);

    /// <summary>Whether any radar on the grid is currently jammed (for the console indicator).</summary>
    public bool IsGridJammed(EntityUid grid) => _jammedGrids.Contains(grid);

    /// <summary>Whether this radar sensor's returns are currently suppressed by jamming.</summary>
    public bool IsRadarJammed(EntityUid sensor) => _jammedRadars.ContainsKey(sensor);

    /// <summary>
    ///     True on the single tick this radar transitions into jamming, handing back the
    ///         jammer it should home on. Used to emit exactly one home-on-jam return
    ///         before the radar goes dark.
    /// </summary>
    public bool TryGetNewlyJammed(EntityUid sensor, out KsJamState state)
    {
        if (_newlyJammedRadars.Contains(sensor))
            return _jammedRadars.TryGetValue(sensor, out state);

        state = default;
        return false;
    }

    /// <summary>
    ///     Rebuilds the emission registry and resolves jamming. Has to run before any sweep of the tick, as ELINT reads the
    ///         registry and a jammed radar detects nothing.
    /// </summary>
    public void Rebuild()
    {
        _radarEmissions.Clear();
        _jammerEmissions.Clear();
        _emittingGrids.Clear();
        _radarEmittingGrids.Clear();

        CollectRadars();
        CollectJammers();
        ResolveJamming();

        ReportJammingChanges();
        ReportEmittingChanges();
    }

    private void CollectRadars()
    {
        var query = EntityQueryEnumerator<KsRadarComponent, KsSensorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var radar, out var sensor, out var xform))
        {
            if (xform.GridUid is not { } grid)
                continue;

            // On == emitting: an operational radar always emits.
            if (!_sensors.IsSensorOperational((uid, sensor, xform)))
                continue;

            _radarEmissions.Add(new KsRadarEmission(
                uid,
                grid,
                xform.MapID,
                _transform.GetWorldPosition(xform),
                sensor.MaxRange * radar.ConeRangeFactor,
                sensor.MaxRange,
                radar.BurnThroughFactor,
                radar.Band,
                radar.Pattern));
            _emittingGrids.Add(grid);
            _radarEmittingGrids.Add(grid);
        }
    }

    private void CollectJammers()
    {
        var query = EntityQueryEnumerator<KsJammerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var jammer, out var xform))
        {
            if (xform.GridUid is not { } grid)
                continue;

            // Radar wins the mutual-exclusion tie: a grid running an operational radar cannot
            // also jam, so a jammer left enabled (via map/VV/admin, since the console toggles
            // flip one off when the other goes on) stays silent while the radar emits.
            if (IsGridJammerSuppressed(grid))
                continue;

            if (!IsJammerOperational((uid, jammer, xform)))
                continue;

            _jammerEmissions.Add(new KsJammerEmission(
                uid,
                grid,
                xform.MapID,
                _transform.GetWorldPosition(xform),
                _transform.GetWorldRotation(xform).Theta,
                jammer.HalfAngle * Math.PI / 180.0,
                jammer.JammingPower,
                jammer.Band,
                jammer.Pattern));
            _emittingGrids.Add(grid);
        }
    }

    /// <summary>
    ///     The falling edge especially touches no contact pool, so nothing else would
    ///         clear the console's JAMMED indicator. Own-grid jam edges in the log leak nothing:
    ///         your radar already knows it is being flooded (that is the JAMMED alarm).
    /// </summary>
    private void ReportJammingChanges()
    {
        foreach (var grid in _jammedGrids)
        {
            if (!_prevJammedGrids.Contains(grid))
                ReportJammingChange(grid, KsEmissionLogKind.JamStart);
        }

        foreach (var grid in _prevJammedGrids)
        {
            if (!_jammedGrids.Contains(grid) && !Deleted(grid))
                ReportJammingChange(grid, KsEmissionLogKind.JamEnd);
        }

        _prevJammedGrids.Clear();
        _prevJammedGrids.UnionWith(_jammedGrids);
    }

    private void ReportJammingChange(EntityUid grid, KsEmissionLogKind kind)
    {
        _contactPools.AppendEmissionLog(EnsureComp<KsSensorContactPoolComponent>(grid), kind, designation: null, name: null);
    }

    /// <summary>
    ///     The ESM deaf chip keys on the emitting set, and pushes are change-gated:
    ///         a power edge (a switched-on radar browning out) touches no pool, so
    ///         nothing else would move the chip.
    /// </summary>
    private void ReportEmittingChanges()
    {
        PushChanged(_prevEmittingGrids, _emittingGrids);
        PushChanged(_prevRadarEmittingGrids, _radarEmittingGrids);
    }

    /// <summary>
    ///     Pushes the consoles of the grids in one set and not the other, then makes <paramref name="previous"/> a copy of
    ///         <paramref name="current"/>.
    /// </summary>
    private void PushChanged(HashSet<EntityUid> previous, HashSet<EntityUid> current)
    {
        previous.SymmetricExceptWith(current);
        foreach (var grid in previous)
            _consoles.ForceConsolePush(grid);

        previous.Clear();
        previous.UnionWith(current);
    }

    /// <summary>
    ///     Decides which radars are jammed this tick. A radar is jammed if its grid's
    ///         centre of mass sits inside any jammer's slice (range + arc, no line of
    ///         sight) AND outside that jammer's burn-through range
    ///         (<c>Power * radar.BurnThroughFactor</c>). One un-beaten jammer is enough
    ///         (jammed-if-any); to recover, a radar must leave the cone or push inside
    ///         burn-through of EVERY covering jammer. Faction-blind and does not jam a
    ///         radar on the jammer's own grid.
    /// </summary>
    private void ResolveJamming()
    {
        // Roll last tick's jammed set forward for rising-edge detection, then clear.
        _wasJammedRadars.Clear();
        foreach (var sensor in _jammedRadars.Keys)
            _wasJammedRadars.Add(sensor);

        _jammedRadars.Clear();
        _newlyJammedRadars.Clear();
        _jammedGrids.Clear();

        if (_jammerEmissions.Count == 0)
            return;

        foreach (var radar in _radarEmissions)
        {
            if (!_physicsQuery.TryGetComponent(radar.Grid, out var physics))
                continue;

            var (gridPos, gridRot) = _transform.GetWorldPositionRotation(radar.Grid);
            var com = gridPos + gridRot.RotateVec(physics.LocalCenter);

            foreach (var jammer in _jammerEmissions)
            {
                if (jammer.MapId != radar.MapId || jammer.Grid == radar.Grid)
                    continue;

                if (!jammer.Contains(com, jammer.Power))
                    continue;

                // Inside the burn-through radius this radar overpowers the jammer.
                var burnThrough = jammer.Power * radar.BurnThroughFactor;
                if ((com - jammer.Pos).Length() <= burnThrough)
                    continue;

                _jammedRadars[radar.Sensor] = new KsJamState(jammer.Jammer, jammer.Grid);
                _jammedGrids.Add(radar.Grid);
                if (!_wasJammedRadars.Contains(radar.Sensor))
                    _newlyJammedRadars.Add(radar.Sensor);

                break; // jammed-if-any: one un-beaten jammer suffices.
            }
        }
    }

    /// <summary>
    ///     The single home-on-jam return a radar emits the tick it becomes jammed: the
    ///         jammer itself, ignoring the radar's normal range and line of sight (the
    ///         jamming noise is the loudest thing in the sky). Obscured => Blip + no
    ///         name/intel; TypeOverride => the Jammer tier; QualityOverride => Bearing,
    ///         because a jammed set knows the noise DIRECTION, not the range. The detection
    ///         still carries the true position (the pool needs the truth for dedup, ghost
    ///         pruning and triangulation); only the client snapshot withholds it. An exact
    ///         fix on the jammer only ever comes from a sensor that resolves it in its own
    ///         right (e.g. radar burn-through against a big enough RCS).
    /// </summary>
    public KsSensorDetection BuildHomeOnJamDetection(KsJamState jam)
    {
        var bounds = new Box2();
        var center = Vector2.Zero;
        var isStatic = false;

        if (_gridQuery.TryGetComponent(jam.JammerGrid, out var grid))
            bounds = grid.LocalAABB;

        if (_physicsQuery.TryGetComponent(jam.JammerGrid, out var physics))
        {
            center = physics.LocalCenter;
            isStatic = physics.BodyType == BodyType.Static;
        }

        var (gridPos, gridRot) = _transform.GetWorldPositionRotation(jam.JammerGrid);
        var com = gridPos + gridRot.RotateVec(center);

        return new KsSensorDetection(
            jam.JammerGrid,
            com,
            gridRot,
            Vector2.Zero,
            isStatic,
            bounds,
            center,
            Name: null,
            Intel: null,
            Obscured: true,
            TypeOverride: KsSensorType.Jammer,
            QualityOverride: KsPositionQuality.Bearing);
    }

    /// <summary>
    ///     Whether the grid mounts any radar (Present) and whether any is switched on
    ///         (Active), for the console radar toggle's visibility and ON/OFF label.
    ///         Uses the switch (Enabled), not live emission, so the button reflects intent
    ///         even when the radar is currently unpowered or unmounted.
    /// </summary>
    public (bool Present, bool Active) GridRadarState(EntityUid grid)
    {
        var present = false;
        var active = false;

        var query = EntityQueryEnumerator<KsRadarComponent, KsSensorComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var sensor, out var xform))
        {
            if (xform.GridUid != grid)
                continue;

            present = true;
            if (sensor.Enabled)
            {
                active = true;
                break;
            }
        }

        return (present, active);
    }

    /// <summary>
    ///     Flips every radar on the grid on/off together (on == emitting): if any is on
    ///         they all go silent, otherwise they all light up.
    /// </summary>
    public void ToggleGridRadar(EntityUid grid)
    {
        var target = !GridRadarState(grid).Active;
        SetGridRadarsEnabled(grid, target);

        // Radar and jammer are mutually exclusive: going active silences the grid's jammers
        // so the ship never emits both at once (radar also wins the tie in CollectJammers).
        if (target)
            SetGridJammersEnabled(grid, false);

        _consoles.ForceConsolePush(grid);
    }

    private void SetGridRadarsEnabled(EntityUid grid, bool enabled)
    {
        var query = EntityQueryEnumerator<KsRadarComponent, KsSensorComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var sensor, out var xform))
        {
            if (xform.GridUid == grid)
                sensor.Enabled = enabled;
        }
    }

    private void SetGridJammersEnabled(EntityUid grid, bool enabled)
    {
        var query = EntityQueryEnumerator<KsJammerComponent, TransformComponent>();
        while (query.MoveNext(out _, out var jammer, out var xform))
        {
            if (xform.GridUid == grid)
                jammer.Enabled = enabled;
        }
    }

    /// <summary>
    ///     Whether an operational radar on this grid is currently silencing its jammers
    ///         (the radar-wins tie in <see cref="CollectJammers"/>). Reachable in
    ///         ordinary play, not just via map/VV: <see cref="KsSensorComponent.Enabled"/>
    ///         defaults true, so constructing a radar array on a jamming ship enters this
    ///         state. Every jammer readout mirrors it so the crew are never told they are
    ///         jamming while they are not.
    /// </summary>
    public bool IsGridJammerSuppressed(EntityUid grid) => _radarEmittingGrids.Contains(grid);

    /// <summary>
    ///     Whether the grid mounts any jammer (Present) and whether any is switched on
    ///         (Active), mirroring <see cref="GridRadarState"/>. Uses the switch (Enabled),
    ///         not live emission, so the button reflects intent even when the jammer is
    ///         currently unpowered or unmounted. The one exception is radar-wins
    ///         suppression: not a transient outage but the grid's own radar deliberately
    ///         overriding the switch, so reporting ON there would be a lie.
    /// </summary>
    public (bool Present, bool Active) GridJammerState(EntityUid grid)
    {
        var present = false;
        var active = false;
        var suppressed = IsGridJammerSuppressed(grid);

        var query = EntityQueryEnumerator<KsJammerComponent, TransformComponent>();
        while (query.MoveNext(out _, out var jammer, out var xform))
        {
            if (xform.GridUid != grid)
                continue;

            present = true;
            if (jammer.Enabled && !suppressed)
            {
                active = true;
                break;
            }
        }

        return (present, active);
    }

    /// <summary>Flips every jammer on the grid on/off together, mirroring <see cref="ToggleGridRadar"/>.</summary>
    public void ToggleGridJammer(EntityUid grid)
    {
        var target = !GridJammerState(grid).Active;
        SetGridJammersEnabled(grid, target);

        // Mutually exclusive with radar: going active silences the grid's radars.
        if (target)
            SetGridRadarsEnabled(grid, false);

        // Un-jamming an enemy radar flips _jammedGrids, which ReportJammingChanges already
        // catches, but the jammer grid's own console still needs this when it carries no
        // radar of its own.
        _consoles.ForceConsolePush(grid);
    }

    /// <summary>
    ///     Whether the grid mounts any ELINT array. Presence only (a passive listener has
    ///         no crew-facing emit switch); gates the ESM tab's precision panel alongside
    ///         <see cref="GridHasRwr"/>. Mounted is enough, like
    ///         <see cref="GridRadarState"/>'s Present: an unpowered array still advertises
    ///         the capability the panel represents.
    /// </summary>
    public bool GridHasElint(EntityUid grid)
    {
        var query = EntityQueryEnumerator<KsElintComponent, KsSensorComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out _, out var xform))
        {
            if (xform.GridUid == grid)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether the grid mounts any radar warning receiver, mirroring
    ///         <see cref="GridHasElint"/>. Gates the ESM tab's warning panel.
    /// </summary>
    public bool GridHasRwr(EntityUid grid)
    {
        var query = EntityQueryEnumerator<KsRwrComponent, KsSensorComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out _, out var xform))
        {
            if (xform.GridUid == grid)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether a jammer is switched on, powered and (if required) externally mounted.
    ///         The emitter-only counterpart of <see cref="KsSensorSystem.IsSensorOperational"/> (a jammer
    ///         is not a sensor).
    /// </summary>
    public bool IsJammerOperational(Entity<KsJammerComponent?, TransformComponent?> jammer)
    {
        if (!Resolve(jammer, ref jammer.Comp1, ref jammer.Comp2))
            return false;

        if (!jammer.Comp1.Enabled || !_power.IsPowered(jammer.Owner))
            return false;

        return !jammer.Comp1.RequireExternalMount || _sensors.IsExternallyMounted(jammer.Owner, jammer.Comp2);
    }
}
