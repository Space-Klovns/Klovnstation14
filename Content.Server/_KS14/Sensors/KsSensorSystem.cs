using System.Linq;
using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Content.Shared.Atmos;
using Content.Shared.Examine;
using Content.Shared.Maps;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Sensors;

/// <summary>
///     Orchestrates the sensor framework: one global tick that sweeps every
///         operational sensor, merges detections into per-grid contact pools,
///         resolves datalink broadcasts between grids, expires stale memory and
///         pushes fresh snapshots to open console UIs. Everything is evaluated on
///         the same tick by design.
/// </summary>
public sealed partial class KsSensorSystem : KsSharedSensorSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private ShuttleConsoleSystem _shuttleConsole = default!;
    [Dependency] private RadarConsoleSystem _radarConsole = default!;
    [Dependency] private KsSensorIntelSystem _intel = default!;
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsDatalinkSystem _datalinks = default!;
    [Dependency] private KsEmissionSystem _emissions = default!;
    [Dependency] private KsContactPictureSystem _pictures = default!;
    [Dependency] private KsSensorCoverageSystem _coverage = default!;
    [Dependency] private KsContactPoolSystem _contactPools = default!;
    [Dependency] private KsContactExpirySystem _contactExpiry = default!;

    /// <summary>
    ///     Global sensor tick: all sensors, datalinks and console pushes run on this
    ///         cadence. Backed by <see cref="KsCCVars.SensorsUpdateInterval"/>.
    /// </summary>
    private TimeSpan _updateInterval;

    private TimeSpan _nextTick;

    /// <summary>
    ///     Set when a derived console state changed without a contact-pool mutation (a
    ///         radar toggled on/off, a grid's jam state flipped), so the next tick's
    ///         change-gated push still fires and the ON/OFF label, emitting cone and
    ///         JAMMED alarm never go stale. Consumed in <see cref="Update"/>.
    /// </summary>
    private bool _forceConsolePush;

    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, KsCCVars.SensorsUpdateInterval, v => _updateInterval = TimeSpan.FromSeconds(v), invokeImmediately: true);

        SubscribeLocalEvent<KsJammerComponent, PowerChangedEvent>(OnEmitterPowerChanged);
        SubscribeLocalEvent<KsJammerComponent, AnchorStateChangedEvent>(OnEmitterAnchorChanged);
        SubscribeLocalEvent<KsJammerComponent, ComponentStartup>(OnEmitterAddedOrRemoved);
        SubscribeLocalEvent<KsJammerComponent, ComponentShutdown>(OnEmitterAddedOrRemoved);
        SubscribeLocalEvent<KsSensorComponent, PowerChangedEvent>(OnEmitterPowerChanged);
        SubscribeLocalEvent<KsSensorComponent, AnchorStateChangedEvent>(OnEmitterAnchorChanged);
        SubscribeLocalEvent<KsSensorComponent, ComponentStartup>(OnEmitterAddedOrRemoved);
        SubscribeLocalEvent<KsSensorComponent, ComponentShutdown>(OnEmitterAddedOrRemoved);
    }

    // Everything below changes what a console draws while mutating no contact pool, so
    // without a forced push the change-gated refresh never fires and the picture
    // latches. On a ship with nothing in its pool (a raider alone in a sector) it
    // latches forever. Rotation matters because the jam wedge follows the mount
    // (ThrusterSystem subscribes MoveEvent for the same reason). Mounting, unmounting,
    // powering and unpowering an emitter change the toggles' visibility and ON/OFF
    // labels the same way.
    [SubscribeLocalEvent]
    private void OnJammerMoved(Entity<KsJammerComponent> ent, ref MoveEvent args)
    {
        // Only rotation reshapes the wedge relative to the grid. Translation of the whole
        // ship moves the console's frame with it, so reacting to it would set the flag
        // every tick the ship is under thrust.
        if (args.NewRotation != args.OldRotation)
            _forceConsolePush = true;
    }

    private void OnEmitterPowerChanged<T>(Entity<T> ent, ref PowerChangedEvent args) where T : IComponent
    {
        _forceConsolePush = true;
    }

    private void OnEmitterAnchorChanged<T>(Entity<T> ent, ref AnchorStateChangedEvent args) where T : IComponent
    {
        _forceConsolePush = true;
    }

    private void OnEmitterAddedOrRemoved<T, TEvent>(Entity<T> ent, ref TEvent args) where T : IComponent
    {
        _forceConsolePush = true;
    }

    // Push a full picture the moment a radar console UI opens, and scrub the
    // stored (PVS-replicated) BUI state when the last viewer leaves. The shuttle
    // console equivalents live as KS14-marked lines in ShuttleConsoleSystem's own
    // handlers: the engine allows only one subscriber per (component, event) pair
    // and it already holds them.
    [SubscribeLocalEvent]
    private void OnRadarConsoleUiOpened(EntityUid uid, RadarConsoleComponent component, BoundUIOpenedEvent args)
    {
        _radarConsole.KsRefreshConsole(uid, component);
    }

    [SubscribeLocalEvent]
    private void OnRadarConsoleUiClosed(EntityUid uid, RadarConsoleComponent component, BoundUIClosedEvent args)
    {
        _radarConsole.KsRefreshConsole(uid, component);
    }

    [SubscribeLocalEvent]
    private void OnSensorExamined(EntityUid uid, KsSensorComponent component, ExaminedEvent args)
    {
        string status;
        if (!component.Enabled)
            status = "ks-sensor-examine-off";
        else if (!_power.IsPowered(uid))
            status = "ks-sensor-examine-unpowered";
        else if (component.RequireExternalMount && !IsExternallyMounted(uid, Transform(uid)))
            status = "ks-sensor-examine-not-mounted";
        else
            status = "ks-sensor-examine-operational";

        args.PushMarkup(Loc.GetString(status));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        if (curTime < _nextTick)
            return;

        // Hitch-safe: never tries to catch up missed ticks.
        _nextTick = curTime + _updateInterval;

        _coverage.ClearCaches();

        // Must precede every sweep: ELINT reads the registry, and jamming has to suppress
        // a radar's detections on the same tick it lands.
        _emissions.Rebuild();

        RunSweeps(curTime);
        _datalinks.Exchange(curTime);
        _contactExpiry.Expire(curTime);

        // Push fresh pictures to whoever is watching, but only if anything actually
        // changed, so a quiet sector generates no console traffic.
        var anyChanged = _contactPools.TakeChanged();

        // These changes mutate no contact pool, so without folding the flag in here the
        // change-gated push would miss them and the console would show stale feedback
        // until an unrelated contact happened to change.
        if (_forceConsolePush)
        {
            anyChanged = true;
            _forceConsolePush = false;
        }

        // See KsSensorPushYawComponent: a watched hull turning is a frame change the client
        // cannot reconstruct itself.
        anyChanged |= _coverage.WatchedGridYawed();

        if (anyChanged)
        {
            _pictures.BeginShare();
            try
            {
                _shuttleConsole.KsRefreshSensorConsoles();
                _radarConsole.KsRefreshOpenUis();
            }
            finally
            {
                _pictures.EndShare();
            }
        }
    }

    /// <summary>
    ///     The live sensor tick cadence, for behaviors that accumulate per tick (ELINT
    ///         focus analysis converts it to progress per sweep).
    /// </summary>
    public TimeSpan UpdateInterval => _updateInterval;

    /// <summary>
    ///     Forces the next tick's console push even though no contact pool changed, for
    ///         derived state living on components (an ELINT's focus progress advancing,
    ///         a focus set/cleared) that consoles must still show moving.
    /// </summary>
    public void ForceConsolePush() => _forceConsolePush = true;

    #region Sweep

    private void RunSweeps(TimeSpan curTime)
    {
        _contactPools.ClearLifeSigns();

        var query = EntityQueryEnumerator<KsSensorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var sensor, out var xform))
        {
            if (xform.GridUid is not { } gridUid)
                continue;

            if (!IsSensorOperational((uid, sensor, xform)))
                continue;

            // Jam suppression is NOT handled here: it rides the radar behavior
            // component (KsRadarSystem.OnSweep bails and emits the home-on-jam
            // return), so the sweep raise stays free of per-behavior branches.
            var ev = new KsSensorSweepEvent((uid, sensor));
            RaiseLocalEvent(uid, ref ev);

            var hasLifeSigns = ev.LifeSigns is { Count: > 0 } || ev.LifeSignFloaters is { Count: > 0 };
            if (ev.Detections.Count == 0 && !hasLifeSigns)
                continue;

            var pool = EnsureComp<KsSensorContactPoolComponent>(gridUid);

            if (hasLifeSigns)
                _contactPools.MergeLifeSigns(pool, ev.LifeSigns, ev.LifeSignFloaters, xform.MapID);

            if (ev.Detections.Count == 0)
                continue;

            var sensorName = _contactPools.GetSensorName(uid);
            var gridName = Name(gridUid);
            var mapId = xform.MapID;
            var sensorWorldPos = _transform.GetWorldPosition(xform);

            foreach (var detection in ev.Detections)
            {
                if (detection.TargetGrid == gridUid)
                    continue;

                // Velocity gating is central: a sensor that hides heading zeroes the
                // velocity once here so nothing downstream ever sees the real motion. The
                // zeroed value lands on this source's own KsSourceRecord, so it binds only
                // contacts this sensor wins and cannot erase a co-tracking sensor's honest
                // reading.
                var effective = sensor.RevealVelocity
                    ? detection
                    : detection with { LinearVelocity = Vector2.Zero };

                // Position quality mirrors the tier override just below: the sensor's
                // YAML default unless this one detection says otherwise (home-on-jam).
                var quality = detection.QualityOverride ?? sensor.ResolvesPosition;

                var source = new KsSourceRecord
                {
                    Sensor = uid,
                    SensorNet = GetNetEntity(uid),
                    SensorName = sensorName,
                    SourceGridNet = GetNetEntity(gridUid),
                    SourceGridName = gridName,
                    Hops = 0,
                    LastSeen = curTime,
                    // An actively obscured target (IFF Hide) OR a sensor that hides
                    // silhouette both degrade to an anonymous blip; only a clear
                    // target on a silhouette-revealing sensor keeps its outline.
                    RenderMode = detection.Obscured || !sensor.RevealSilhouette
                        ? KsContactRenderMode.Blip
                        : sensor.RenderMode,
                    // A detection may file under a different tier than its producing
                    // sensor (an ELINT sensor filing a located jammer as a Jammer
                    // return, a jammed radar's home-on-jam return likewise).
                    Type = detection.TypeOverride ?? sensor.Type,
                    Quality = quality,
                    Name = sensor.ProvidesName && !detection.Obscured ? detection.Name : null,
                    Intel = detection.Intel,
                    LinearVelocity = effective.LinearVelocity,
                    Band = detection.Band,
                    Pattern = detection.Pattern,
                };

                if (quality == KsPositionQuality.Bearing)
                {
                    // The measured ray, frozen at sweep time (see KsSourceRecord.BearingOrigin):
                    // apex at the sensor mount, direction toward the target's true position.
                    var delta = detection.WorldPosition - sensorWorldPos;
                    source.BearingOrigin = sensorWorldPos;
                    source.Bearing = Math.Atan2(delta.Y, delta.X);
                    source.BearingAccuracy = sensor.BearingAccuracy;
                    source.TriangulateMinBaseline = sensor.TriangulateMinBaseline;
                    source.SignalStrength = detection.SignalStrength;

                    // Roll this sensor's previous bearing of the same contact forward so
                    // the snapshot builder can classify drift from the last two
                    // measurements. Same-tick duplicates (two radars on one emitter grid)
                    // keep the first detection via UpsertSource, so only a genuinely older
                    // measurement becomes history.
                    if (pool.Contacts.TryGetValue(detection.TargetGrid, out var prior)
                        && prior.Sources.TryGetValue(uid, out var priorSource)
                        && priorSource.Quality == KsPositionQuality.Bearing
                        && priorSource.LastSeen < curTime)
                    {
                        source.PrevBearing = priorSource.Bearing;
                        source.PrevBearingAt = priorSource.LastSeen;
                    }
                }

                _contactPools.MergeDetection(pool, effective, source, mapId);
            }
        }
    }

    /// <summary>
    ///     Whether the sensor is switched on, powered and (if required)
    ///         externally mounted: anchored with at least one spaced neighbor tile,
    ///         and (if it needs cooling) standing in air that is not too hot.
    /// </summary>
    public bool IsSensorOperational(Entity<KsSensorComponent?, TransformComponent?> sensor)
    {
        if (!Resolve(sensor, ref sensor.Comp1, ref sensor.Comp2))
            return false;

        if (!sensor.Comp1.Enabled || !_power.IsPowered(sensor.Owner))
            return false;

        if (sensor.Comp1.RequireExternalMount && !IsExternallyMounted(sensor.Owner, sensor.Comp2))
            return false;

        return IsCooled((sensor.Owner, sensor.Comp1));
    }

    private bool IsCooled(Entity<KsSensorComponent> sensor)
    {
        if (sensor.Comp.MaxAmbientTemperature is not { } maxTemperature)
            return true;

        // Vacuum carries no heat to speak of, so it counts as cool.
        return _atmosphereSystem.GetContainingMixture(sensor.Owner) is not { } mixture
               || mixture.TotalMoles <= Atmospherics.GasMinMoles
               || mixture.Temperature <= maxTemperature;
    }

    public bool IsExternallyMounted(EntityUid uid, TransformComponent xform)
    {
        if (!xform.Anchored || xform.GridUid is not { } gridUid || !_gridQuery.TryGetComponent(gridUid, out var grid))
            return false;

        var indices = _map.TileIndicesFor(gridUid, grid, xform.Coordinates);

        foreach (var offset in new[] { Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right })
        {
            // IsSpace (the same "faces vacuum" test ThrusterSystem uses for nozzle
            // exposure) counts bare void and lattice/scaffolding, not just empty tiles.
            // A sensor beside the exterior frame is mounted externally.
            if (_turf.IsSpace(_map.GetTileRef(gridUid, grid, indices + offset)))
                return true;
        }

        return false;
    }

    #endregion
}
