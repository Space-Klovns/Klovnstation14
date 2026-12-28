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
using Content.Shared.GameTicking;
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

    /// <summary>
    ///     Global sensor tick: all sensors, datalinks and console pushes run on this
    ///         cadence. Backed by <see cref="KsCCVars.SensorsUpdateInterval"/>.
    /// </summary>
    private TimeSpan _updateInterval;

    /// <summary>
    ///     Sources older than this are pruned from a contact (the freshest one is always
    ///         kept for attribution). Backed by <see cref="KsCCVars.SensorsSourceRetention"/>.
    /// </summary>
    private TimeSpan _sourceRetention;

    /// <summary>
    ///     Base number of ticks a contact stays a live track after its last sighting.
    ///         Backed by <see cref="KsCCVars.SensorsLiveWindowTicks"/>.
    /// </summary>
    private int _liveWindowTicks;

    /// <summary>
    ///     Bearing drift rate (deg/s) above which a track reads DRIFTING.
    ///         Backed by <see cref="KsCCVars.SensorsDriftThreshold"/>.
    /// </summary>
    private float _driftThreshold;

    /// <summary>
    ///     Emission-log ring size. Backed by <see cref="KsCCVars.SensorsEmissionLogEntries"/>.
    /// </summary>
    private int _emissionLogEntries;

    private TimeSpan _nextTick;

    /// <summary>
    ///     Set when a derived console state changed without a contact-pool mutation (a
    ///         radar toggled on/off, a grid's jam state flipped), so the next tick's
    ///         change-gated push still fires and the ON/OFF label, emitting cone and
    ///         JAMMED alarm never go stale. Consumed in <see cref="Update"/>.
    /// </summary>
    private bool _forceConsolePush;

    /// <summary>Transmitters each receiver heard last tick, for receiver UIs.</summary>
    private readonly Dictionary<EntityUid, int> _heardTransmitters = new();

    /// <summary>
    ///     Ally grids whose contact-relaying datalink each grid heard last tick: the
    ///         network whose coverage cones the sector map may draw. Gated on
    ///         <see cref="KsDatalinkTransmitterComponent.RelayContacts"/>, since a
    ///         self-report-only beacon shares its position, not its picture. Rebuilt
    ///         every datalink tick alongside <see cref="_heardTransmitters"/>.
    /// </summary>
    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _coverageLinks = new();

    /// <summary>Last tick's links: forming/dying links redraw the picture while mutating no pool, and a receiver losing its LAST ally needs one push to clear the cone.</summary>
    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _lastCoverageLinks = new();

    /// <summary>
    ///     Relaying allies' poses as of the last change-mark: relayed cones are
    ///         console-frame snapshots, so a moving ally must re-push its receivers.
    ///         Measured against the last MARK so a slow drift still accumulates.
    /// </summary>
    private readonly Dictionary<EntityUid, (Vector2 Pos, Angle Yaw)> _lastLinkPose = new();

    private readonly HashSet<EntityUid> _linkSourceScratch = new();
    private readonly List<EntityUid> _poseEvictScratch = new();

    /// <summary>Squared metres of ally drift that forces a receiver push; a parked grid moves exactly zero.</summary>
    private const float LinkMoveEpsilonSq = 0.01f * 0.01f;

    /// <summary>
    ///     Per-tick cache of computed sensor coverage regions, so several
    ///         consoles on one grid share the (occluder-ray) work each push.
    /// </summary>
    private readonly Dictionary<EntityUid, (GameTick Tick, List<KsSensorRegionState>? Regions)> _regionCache = new();

    /// <summary>
    ///     Per-tick cache of each sensor's (or jammer's) WORLD-space coverage fan,
    ///         keyed by the mount entity. A relay network would otherwise recompute
    ///         the same occluder-raycast fan once per receiving console grid; the
    ///         region cache above can't help there because each receiver files the
    ///         points in its own local frame. Good for one tick only, as a console opened
    ///         between sensor ticks would otherwise get the fan where the ship was.
    /// </summary>
    private readonly Dictionary<EntityUid, (GameTick Tick, List<Vector2>? World, bool Emitting)> _fanCache = new();

    /// <summary>
    ///     The next emitter designation number ("E-004"). One counter for every pool, so two grids that each
    ///         heard a different emitter never give both the same label, which a datalink would then put side by
    ///         side on one console. It only goes up: a number a dead emitter had would relabel history.
    /// </summary>
    private int _nextDesignation = 1;

    /// <summary>Scratch: the sources of the relayed record being ingested that are within the hop limit.</summary>
    private readonly List<KsSourceRecord> _ingestedSources = new();

    /// <summary>
    ///     Scratch, rebuilt each expiry pass: every operational sensor grouped by
    ///         the grid it rides, so a grid's memory ghosts can be tested against
    ///         its own sensors' current view (the "look and it's gone" prune).
    /// </summary>
    private readonly Dictionary<EntityUid, List<Entity<KsSensorComponent>>> _operationalSensorsByGrid = new();

    private readonly List<EntityUid> _yawScratch = new();

    /// <summary>
    ///     The contacts each grid's consoles have been built, during a push; null outside one.
    /// </summary>
    private Dictionary<EntityUid, List<KsSensorContactState>>? _pushContacts;
    private readonly Dictionary<EntityUid, List<KsSensorContactState>> _pushContactsBuffer = new();

    /// <summary>Yaw delta (radians, ~0.06 degrees) past which a watched grid's rotation forces a push. Measured against the LAST PUSH, so a slow roll still accumulates into one.</summary>
    private const double YawPushEpsilon = 0.001;

    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<KsSensorPushYawComponent> _pushYawQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, KsCCVars.SensorsUpdateInterval, v => _updateInterval = TimeSpan.FromSeconds(v), invokeImmediately: true);
        Subs.CVar(_cfg, KsCCVars.SensorsSourceRetention, v => _sourceRetention = TimeSpan.FromSeconds(v), invokeImmediately: true);
        Subs.CVar(_cfg, KsCCVars.SensorsLiveWindowTicks, v => _liveWindowTicks = v, invokeImmediately: true);
        Subs.CVar(_cfg, KsCCVars.SensorsDriftThreshold, v => _driftThreshold = v, invokeImmediately: true);
        Subs.CVar(_cfg, KsCCVars.SensorsEmissionLogEntries, v => _emissionLogEntries = Math.Max(1, v), invokeImmediately: true);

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

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        _nextDesignation = 1;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        if (curTime < _nextTick)
            return;

        // Hitch-safe: never tries to catch up missed ticks.
        _nextTick = curTime + _updateInterval;

        // Drop last tick's coverage caches so they can never accumulate entries for
        // grids/sensors since deleted. They only need to dedupe region builds across
        // the consoles pushed within a single tick.
        _regionCache.Clear();
        _fanCache.Clear();

        // Must precede every sweep: ELINT reads the registry, and jamming has to suppress
        // a radar's detections on the same tick it lands (see KsSensorSystem.Emissions.cs).
        RebuildEmissions();

        RunSweeps(curTime);
        RunDatalink(curTime);
        // Outside RunDatalink: its no-transmitters early return must still let a
        // dead network push its receivers one last clear.
        MarkCoverageLinkChanges();
        RunExpiry(curTime);

        // Push fresh pictures to whoever is watching, but only if anything actually
        // changed, so a quiet sector generates no console traffic.
        var anyChanged = false;
        var poolQuery = EntityQueryEnumerator<KsSensorContactPoolComponent>();
        while (poolQuery.MoveNext(out _, out var pool))
        {
            anyChanged |= pool.Changed;
            pool.Changed = false;
        }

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
        anyChanged |= WatchedGridYawed();

        if (anyChanged)
        {
            // Every console of a grid shows the same contacts, so build them once for the lot. Only for this push:
            //      anything between pushes may have changed them.
            _pushContacts = _pushContactsBuffer;
            try
            {
                _shuttleConsole.KsRefreshSensorConsoles();
                _radarConsole.KsRefreshOpenUis();
            }
            finally
            {
                _pushContacts = null;
                _pushContactsBuffer.Clear();
            }
        }
    }

    /// <summary>How many transmitters the given receiver ingested from last tick.</summary>
    public int GetHeardCount(EntityUid receiver)
    {
        return _heardTransmitters.GetValueOrDefault(receiver);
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

    /// <summary>
    ///     Whether a console on <paramref name="gridUid"/> may order focus analysis on
    ///         <paramref name="target"/>: the pool must currently ROSTER it as a
    ///         designated emitter (designated AND not tombstoned AND on the console's
    ///         map), the exact visibility test <see cref="BuildContactStates"/> applies.
    ///         Anything less is an oracle: a designated-but-hidden record (confirmed
    ///         gone, or charted on another map) survives in the pool exactly as long as
    ///         its grid is alive, so accepting it would let a modified client probe
    ///         hidden records and read "escaped vs destroyed" off the observable focus
    ///         state.
    /// </summary>
    public bool CanFocusContact(EntityUid gridUid, EntityUid target)
    {
        if (!TryComp<KsSensorContactPoolComponent>(gridUid, out var pool)
            || !pool.Contacts.TryGetValue(target, out var record))
            return false;

        return record.Designation != null
            && IsCharted(record, Transform(gridUid).MapID);
    }

    /// <summary>
    ///     Appends one entry to a grid pool's emission log, dropping the oldest past the
    ///         ring cap, and marks the pool changed so the push fires.
    /// </summary>
    private void AppendEmissionLog(KsSensorContactPoolComponent pool, KsEmissionLogKind kind, string? designation, string? name)
    {
        pool.EmissionLog.Add(new KsEmissionLogEntry(_timing.CurTime, kind, designation, name));

        var excess = pool.EmissionLog.Count - _emissionLogEntries;
        if (excess > 0)
            pool.EmissionLog.RemoveRange(0, excess);

        pool.Changed = true;
    }

    private KsLiveWindow GetLiveWindow(TimeSpan curTime)
    {
        return new KsLiveWindow(curTime, _updateInterval, _liveWindowTicks);
    }

    #region Sweep

    private void RunSweeps(TimeSpan curTime)
    {
        // Life signs are sweep-fresh: wipe up front so a sweep that resolves nothing
        // reads back as nothing, marking Changed so an emptied picture pushes once.
        var lifeQuery = EntityQueryEnumerator<KsSensorContactPoolComponent>();
        while (lifeQuery.MoveNext(out _, out var lifePool))
        {
            if (lifePool.LifeSigns.Count == 0 && lifePool.LifeSignFloaters.Count == 0)
                continue;

            lifePool.LifeSigns.Clear();
            lifePool.LifeSignFloaters.Clear();
            lifePool.Changed = true;
        }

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
                MergeLifeSigns(pool, ev.LifeSigns, ev.LifeSignFloaters, xform.MapID);

            if (ev.Detections.Count == 0)
                continue;

            var sensorName = GetSensorName(uid);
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

                MergeDetection(pool, effective, source, mapId);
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

    private bool IsExternallyMounted(EntityUid uid, TransformComponent xform)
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

    /// <summary>Co-tracking IRSTs report the same everyone-aboard list, so the first writer wins; floaters union by creature since lines of sight differ.</summary>
    private static void MergeLifeSigns(KsSensorContactPoolComponent pool, Dictionary<EntityUid, List<Vector2>>? aboard, Dictionary<EntityUid, Vector2>? floaters, MapId mapId)
    {
        if (aboard != null)
        {
            foreach (var (grid, offsets) in aboard)
                pool.LifeSigns.TryAdd(grid, offsets);
        }

        if (floaters != null)
        {
            foreach (var (creature, pos) in floaters)
                pool.LifeSignFloaters.TryAdd(creature, pos);
        }

        pool.LifeSignsMapId = mapId;
        pool.Changed = true;
    }

    private KsSensorName GetSensorName(EntityUid sensorUid)
    {
        var metadataComponent = MetaData(sensorUid);
        return metadataComponent.EntityPrototype is { } prototype && metadataComponent.EntityName == prototype.Name
            ? new KsSensorName(prototype.ID, null)
            : new KsSensorName(null, metadataComponent.EntityName);
    }

    private void MergeDetection(KsSensorContactPoolComponent pool, KsSensorDetection detection, KsSourceRecord source, MapId mapId)
    {
        var record = GetOrNewRecord(pool, detection.TargetGrid);

        if (source.LastSeen >= record.LastSeen)
        {
            record.MapId = mapId;
            record.WorldPosition = detection.WorldPosition;
            record.Rotation = detection.Rotation;
            record.LinearVelocity = detection.LinearVelocity;
            record.Static = detection.Static;
            record.LocalBounds = detection.LocalBounds;
            record.LocalCenter = detection.LocalCenter;
            record.LastSeen = source.LastSeen;
            pool.Changed = true;
        }

        if (UpsertSource(record, source))
            pool.Changed = true;

        if (ApplyKnownIntel(record, source.Intel, source.LastSeen, source.Name))
            pool.Changed = true;

        // First filing from an emitter-class source names the emitter ("E-004").
        // Own sweeps only reach here (relays go through Ingest, which carries the
        // designation with the record), so the assigning grid is this pool's own:
        // for a zero-hop source, SourceGridNet IS the pool grid.
        if (record.Designation == null && KsContactRules.IsEmitterClass(source.Type))
        {
            record.Designation = $"E-{_nextDesignation:000}";
            _nextDesignation++;
            record.FirstSeen = source.LastSeen;
            record.DesignatedBy = source.SourceGridNet;
            pool.Changed = true;
            // The emission-log entry comes from the expiry pass's emitter-live edge
            // detector, which also covers re-acquisitions and relayed tracks.
        }
    }

    /// <summary>
    ///     Folds a source's freshly detected intel and name into a record's sticky
    ///         last-known store: for every readout whose prototype is
    ///         <see cref="KsSensorIntelPrototype.Sticky"/>, and for the name, keeps the
    ///         newest value so it survives after the detecting sensor loses track (a
    ///         mass/size read by a visual pass stays under IRST-only tracking).
    ///         Non-sticky readouts are skipped: they come straight from the live sources
    ///         in <see cref="BuildIntel"/>. Returns whether anything changed.
    /// </summary>
    private bool ApplyKnownIntel(KsContactRecord record, Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>? intel, TimeSpan seen, string? name)
    {
        var changed = false;

        if (intel != null)
        {
            foreach (var (field, value) in intel)
            {
                if (!ProtoMan.TryIndex(field, out var proto) || !proto.Sticky)
                    continue;

                if (record.KnownIntel.TryGetValue(field, out var existing) && seen <= existing.Seen)
                    continue;

                record.KnownIntel[field] = new KsKnownIntel(value, seen);
                changed = true;
            }
        }

        if (name != null && seen > record.KnownNameSeen)
        {
            record.KnownName = name;
            record.KnownNameSeen = seen;
            changed = true;
        }

        return changed;
    }

    private KsContactRecord GetOrNewRecord(KsSensorContactPoolComponent pool, EntityUid target)
    {
        if (pool.Contacts.TryGetValue(target, out var record))
            return record;

        record = new KsContactRecord
        {
            TargetGrid = target,
            TargetNet = GetNetEntity(target),
        };
        pool.Contacts[target] = record;
        return record;
    }

    /// <summary>
    ///     Inserts or updates the per-origin-sensor source record for a contact, keeping
    ///         the freshest (lowest-hop) report when the same origin sensor reports
    ///         again. Returns true only when the stored record actually changed, so
    ///         callers know whether to re-send.
    /// </summary>
    private static bool UpsertSource(KsContactRecord record, KsSourceRecord source)
    {
        if (record.Sources.TryGetValue(source.Sensor, out var existing)
            && (existing.LastSeen > source.LastSeen
                || existing.LastSeen == source.LastSeen && existing.Hops <= source.Hops))
        {
            return false;
        }

        record.Sources[source.Sensor] = source;
        return true;
    }

    #endregion

    #region Datalink

    private void RunDatalink(TimeSpan curTime)
    {
        _heardTransmitters.Clear();
        _coverageLinks.Clear();

        // Snapshot every transmitter's broadcast BEFORE any ingest so
        // propagation is exactly one hop per tick and order-independent.
        // Per-transmitter (not per-grid) so self-reports are attributed to
        // the transmitter actually reaching you, per frequency.
        var snapshots = new Dictionary<EntityUid, List<KsContactRecord>>();

        var txQuery = EntityQueryEnumerator<KsDatalinkTransmitterComponent, TransformComponent>();
        var transmitters = new List<(EntityUid Uid, KsDatalinkTransmitterComponent Comp, TransformComponent Xform, EntityUid Grid)>();

        while (txQuery.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.GridUid is not { } gridUid)
                continue;

            // A power-independent beacon (IgnorePower) emits with no APC at all;
            // otherwise the transmitter needs power like any machine.
            if (!comp.Enabled || comp.PowerFraction <= 0f || (!comp.IgnorePower && !_power.IsPowered(uid)))
                continue;

            // A transmitter with nothing to say (e.g. AnnounceSelf off with an empty
            // pool, or RelayContacts off and no self-report) broadcasts an empty
            // snapshot. Skip it so a silent config never counts as "heard" by a receiver
            // and never joins the tick's transmitter set.
            var snapshot = BuildBroadcastSnapshot(gridUid, (uid, comp), curTime);
            if (snapshot.Count == 0)
                continue;

            transmitters.Add((uid, comp, xform, gridUid));
            snapshots[uid] = snapshot;
        }

        if (transmitters.Count == 0)
            return;

        var rxQuery = EntityQueryEnumerator<KsDatalinkReceiverComponent, TransformComponent>();
        while (rxQuery.MoveNext(out var rxUid, out var rx, out var rxXform))
        {
            if (rxXform.GridUid is not { } rxGrid)
                continue;

            if (!rx.Enabled || !_power.IsPowered(rxUid))
                continue;

            var rxPos = _transform.GetWorldPosition(rxXform);
            var heard = 0;

            foreach (var tx in transmitters)
            {
                if (tx.Grid == rxGrid)
                    continue;

                // A public beacon (BroadcastAllFrequencies) is heard on every
                // channel; otherwise the receiver must be tuned to its frequency.
                if (!tx.Comp.BroadcastAllFrequencies && tx.Comp.Frequency != rx.Frequency)
                    continue;

                if (tx.Xform.MapID != rxXform.MapID)
                    continue;

                // A sector-wide beacon (UnlimitedRange) skips distance falloff
                // entirely; otherwise reach is MaxRange scaled by the power slider.
                if (!tx.Comp.UnlimitedRange)
                {
                    var effectiveRange = tx.Comp.MaxRange * tx.Comp.PowerFraction;
                    var txPos = _transform.GetWorldPosition(tx.Xform);

                    if ((txPos - rxPos).LengthSquared() > effectiveRange * effectiveRange)
                        continue;
                }

                heard++;
                var pool = EnsureComp<KsSensorContactPoolComponent>(rxGrid);
                Ingest(pool, rxGrid, snapshots[tx.Uid], tx.Comp.HopLimit, curTime);

                // A pure repeater (AnnounceSelf off) withholds its own position from
                // the network, and its coverage cones would hand that exact position
                // (apex = the mount) plus facing to every listener, so cones relay only
                // when the transmitter announces itself too.
                if (tx.Comp.RelayContacts && tx.Comp.AnnounceSelf)
                    _coverageLinks.GetOrNew(rxGrid).Add(tx.Grid);
            }

            if (heard > 0)
                _heardTransmitters[rxUid] = heard;
        }
    }

    /// <summary>
    ///     Marks receiver pools changed for network-picture changes no pool records;
    ///         replaces blanket-pushing every console while any link existed anywhere.
    /// </summary>
    private void MarkCoverageLinkChanges()
    {
        foreach (var (rxGrid, allies) in _coverageLinks)
        {
            if (!_lastCoverageLinks.TryGetValue(rxGrid, out var old) || !old.SetEquals(allies))
                MarkPoolChanged(rxGrid);
        }

        foreach (var rxGrid in _lastCoverageLinks.Keys)
        {
            if (!_coverageLinks.ContainsKey(rxGrid))
                MarkPoolChanged(rxGrid);
        }

        _lastCoverageLinks.Clear();
        _linkSourceScratch.Clear();
        foreach (var (rxGrid, allies) in _coverageLinks)
        {
            _lastCoverageLinks[rxGrid] = new HashSet<EntityUid>(allies);
            _linkSourceScratch.UnionWith(allies);
        }

        // Drop dead sources' bases so a returning ally starts fresh.
        _poseEvictScratch.Clear();
        foreach (var txGrid in _lastLinkPose.Keys)
        {
            if (!_linkSourceScratch.Contains(txGrid))
                _poseEvictScratch.Add(txGrid);
        }

        foreach (var txGrid in _poseEvictScratch)
            _lastLinkPose.Remove(txGrid);

        foreach (var txGrid in _linkSourceScratch)
        {
            var (pos, rot) = _transform.GetWorldPositionRotation(txGrid);
            if (_lastLinkPose.TryGetValue(txGrid, out var last))
            {
                if ((pos - last.Pos).LengthSquared() < LinkMoveEpsilonSq
                    && Math.Abs(Angle.ShortestDistance(last.Yaw, rot).Theta) < YawPushEpsilon)
                {
                    continue;
                }

                foreach (var (rxGrid, allies) in _coverageLinks)
                {
                    if (allies.Contains(txGrid))
                        MarkPoolChanged(rxGrid);
                }
            }
            // A NEW source needs no mark (the link diff above covered it), only a base.

            _lastLinkPose[txGrid] = (pos, rot);
        }
    }

    private void MarkPoolChanged(EntityUid gridUid)
    {
        if (TryComp<KsSensorContactPoolComponent>(gridUid, out var pool))
            pool.Changed = true;
    }

    /// <summary>
    ///     What a grid tells the world: its full pool (live + memory) plus a self-report,
    ///         because being in a network reveals you to your network.
    /// </summary>
    private List<KsContactRecord> BuildBroadcastSnapshot(EntityUid gridUid, Entity<KsDatalinkTransmitterComponent> transmitter, TimeSpan curTime)
    {
        var transmitterUid = transmitter.Owner;
        var comp = transmitter.Comp;

        var snapshot = new List<KsContactRecord>();

        // Relay what we know about OTHER grids only when configured to; a pure
        // position beacon (RelayContacts false) forwards none of its own pool.
        if (comp.RelayContacts && TryComp<KsSensorContactPoolComponent>(gridUid, out var pool))
        {
            foreach (var record in pool.Contacts.Values)
            {
                if (Deleted(record.TargetGrid))
                    continue;

                // Nor one our own sensors confirmed gone: we don't relay intel we have
                // personally disproven.
                if (record.IsTombstoned)
                    continue;

                var relayed = record.Clone();
                if (!comp.RevealName)
                    HideSourceGridName(relayed, GetNetEntity(gridUid));

                snapshot.Add(relayed);
            }
        }

        // Announce our own grid only when configured to; a pure relay/repeater
        // (AnnounceSelf false) forwards allies' tracks but never reveals itself.
        if (comp.AnnounceSelf
            && _physicsQuery.TryGetComponent(gridUid, out var physics)
            && _gridQuery.TryGetComponent(gridUid, out var grid))
        {
            var (worldPos, worldRot) = _transform.GetWorldPositionRotation(gridUid);

            var selfRecord = new KsContactRecord
            {
                TargetGrid = gridUid,
                TargetNet = GetNetEntity(gridUid),
                MapId = Transform(gridUid).MapID,
                WorldPosition = worldPos + worldRot.RotateVec(physics.LocalCenter),
                Rotation = worldRot,
                LinearVelocity = physics.LinearVelocity,
                Static = physics.BodyType == Robust.Shared.Physics.BodyType.Static,
                LocalBounds = grid.LocalAABB,
                LocalCenter = physics.LocalCenter,
                LastSeen = curTime,
            };

            selfRecord.Sources[transmitterUid] = new KsSourceRecord
            {
                Sensor = transmitterUid,
                SensorNet = GetNetEntity(transmitterUid),
                SensorName = GetSensorName(transmitterUid),
                SourceGridNet = GetNetEntity(gridUid),
                SourceGridName = comp.RevealName ? Name(gridUid) : null,
                Hops = 0,
                LastSeen = curTime,
                // How the self-report renders on allied consoles: a full announce
                // is a crisp Outline silhouette, an anonymous beacon a Blip dot.
                RenderMode = comp.SelfRenderMode,
                // An ally announcing itself over datalink is perfect knowledge:
                // filed as the top (visual) tier so it renders crisp, then tinted
                // as an ally by the client's self-report check. Exact for the same
                // reason: a ship knows exactly where it is.
                Type = KsSensorType.VisualSearch,
                Quality = KsPositionQuality.Exact,
                // Carry the grid's name only when configured to; otherwise an
                // anonymous outline at the transmitter's position.
                Name = comp.RevealName ? Name(gridUid) : null,
                // Convey everything a sensor would: a receiver-only grid should
                // learn the transmitting ship's size/mass/top speed, not just its
                // position and outline. Same evaluator the shipboard sensors use.
                Intel = _intel.Evaluate(comp.Intel, gridUid, physics, grid),
                // Ungated, unlike a sensor's: a ship reporting its own motion is
                // perfect knowledge, so there is nothing to hide from itself.
                LinearVelocity = physics.LinearVelocity,
            };

            // A silent transmitter still teaches allies its own sticky intel, so a
            // receiver that later loses the relay keeps the ship's last-known readout.
            var selfSource = selfRecord.Sources[transmitterUid];
            ApplyKnownIntel(selfRecord, selfSource.Intel, curTime, selfSource.Name);

            snapshot.Add(selfRecord);
        }

        return snapshot;
    }

    /// <summary>
    ///     Takes a grid's name off everything its own sensors saw, for a transmitter that keeps the name to itself.
    /// </summary>
    private static void HideSourceGridName(KsContactRecord record, NetEntity gridNetEntity)
    {
        foreach (var (sensorUid, source) in record.Sources.ToArray())
        {
            if (source.SourceGridNet == gridNetEntity)
                record.Sources[sensorUid] = source with { SourceGridName = null };
        }
    }

    private void Ingest(KsSensorContactPoolComponent pool, EntityUid poolGrid, List<KsContactRecord> snapshot, int hopLimit, TimeSpan curTime)
    {
        foreach (var incoming in snapshot)
        {
            if (incoming.TargetGrid == poolGrid)
                continue;

            // If every incoming source is already at the hop limit, relaying this contact
            // would mint a sourceless record: it never prunes (source pruning keeps the
            // freshest, expiry only tombstones via own sensors), renders as a phantom
            // default-tier blip and rebroadcasts onward, cascading the target's position
            // past the hop cap HopLimit exists to enforce. Drop it before the record is
            // ever created.
            var freshestSeen = CollectSourcesWithinHopLimit(incoming, hopLimit);
            if (_ingestedSources.Count == 0)
                continue;

            // The sighting the rest of the record comes from may be one that travelled too far. Its position must
            // not arrive with an older source that didn't, and without a position there's no track to start.
            var sightingSurvives = freshestSeen >= incoming.LastSeen;
            if (!sightingSurvives && !pool.Contacts.ContainsKey(incoming.TargetGrid))
                continue;

            var record = GetOrNewRecord(pool, incoming.TargetGrid);

            if (sightingSurvives)
            {
                IngestSighting(pool, record, incoming);
                IngestKnownIntel(pool, record, incoming);
            }

            // Judged over both sides together: taking in a source that expiry then prunes again would mark the
            //      pool changed, and rebuild every console, each tick for as long as the ally sends it.
            var kept = new KsKeptSources(curTime - _sourceRetention);
            foreach (var source in record.Sources.Values)
                kept.Consider(source);
            foreach (var source in _ingestedSources)
                kept.Consider(source);

            foreach (var source in _ingestedSources)
            {
                if (kept.Keeps(source) && UpsertSource(record, source))
                    pool.Changed = true;
            }

            IngestDesignation(pool, record, incoming);
        }
    }

    /// <summary>
    ///     Fills <see cref="_ingestedSources"/> with the sources of a relayed record that are still within
    ///         <paramref name="hopLimit"/> one hop on. Returns when the freshest of them saw the target.
    /// </summary>
    private TimeSpan CollectSourcesWithinHopLimit(KsContactRecord incoming, int hopLimit)
    {
        _ingestedSources.Clear();
        var freshestSeen = TimeSpan.MinValue;

        foreach (var source in incoming.Sources.Values)
        {
            if (source.Hops + 1 > hopLimit)
                continue;

            _ingestedSources.Add(source with { Hops = source.Hops + 1 });

            if (source.LastSeen > freshestSeen)
                freshestSeen = source.LastSeen;
        }

        return freshestSeen;
    }

    private static void IngestSighting(KsSensorContactPoolComponent pool, KsContactRecord record, KsContactRecord incoming)
    {
        if (incoming.LastSeen <= record.LastSeen)
            return;

        record.MapId = incoming.MapId;
        record.WorldPosition = incoming.WorldPosition;
        record.Rotation = incoming.Rotation;
        record.LinearVelocity = incoming.LinearVelocity;
        record.Static = incoming.Static;
        record.LocalBounds = incoming.LocalBounds;
        record.LocalCenter = incoming.LocalCenter;
        record.LastSeen = incoming.LastSeen;
        pool.Changed = true;
    }

    /// <summary>
    ///     Sticky intel and name ride the relay so a receiver that later loses the
    ///         source keeps the last-known readout, exactly as an own-sensor track does.
    /// </summary>
    private static void IngestKnownIntel(KsSensorContactPoolComponent pool, KsContactRecord record, KsContactRecord incoming)
    {
        foreach (var (field, known) in incoming.KnownIntel)
        {
            if (record.KnownIntel.TryGetValue(field, out var existing) && known.Seen <= existing.Seen)
                continue;

            record.KnownIntel[field] = known;
            pool.Changed = true;
        }

        if (incoming.KnownName != null && incoming.KnownNameSeen > record.KnownNameSeen)
        {
            record.KnownName = incoming.KnownName;
            record.KnownNameSeen = incoming.KnownNameSeen;
            pool.Changed = true;
        }
    }

    private static void IngestDesignation(KsSensorContactPoolComponent pool, KsContactRecord record, KsContactRecord incoming)
    {
        // Designations converge fleet-wide on the earliest assignment: two grids that
        // independently designated the same emitter settle on whoever filed it first,
        // tie broken by the lower assigning grid so both sides pick the same winner
        // (the TARGET entity is identical on both sides and cannot break the tie).
        // The metadata is adopted even when the visible string happens to match (both
        // pools independently picked "E-001"): otherwise the two sides keep different
        // FirstSeen keys for one label and a later three-way conflict resolves
        // differently on each.
        if (incoming.Designation == null)
            return;

        var adopt = record.Designation == null
            || incoming.FirstSeen < record.FirstSeen
            || incoming.FirstSeen == record.FirstSeen && incoming.DesignatedBy.CompareTo(record.DesignatedBy) < 0;

        if (adopt
            && (record.Designation != incoming.Designation
                || record.FirstSeen != incoming.FirstSeen
                || record.DesignatedBy != incoming.DesignatedBy))
        {
            // Only a visible label change re-pushes consoles; the metadata
            // alone renders nothing.
            if (record.Designation != incoming.Designation)
                pool.Changed = true;

            record.Designation = incoming.Designation;
            record.FirstSeen = incoming.FirstSeen;
            record.DesignatedBy = incoming.DesignatedBy;
        }
    }

    #endregion

    #region Expiry

    private void PruneSources(KsContactRecord record, TimeSpan curTime)
    {
        if (record.Sources.Count <= 1)
            return;

        var kept = new KsKeptSources(curTime - _sourceRetention);
        foreach (var source in record.Sources.Values)
            kept.Consider(source);

        foreach (var source in record.Sources.Values.ToArray())
        {
            if (!kept.Keeps(source))
                record.Sources.Remove(source.Sensor);
        }
    }

    private void RunExpiry(TimeSpan curTime)
    {
        GatherOperationalSensors();

        var pruneRecords = new List<EntityUid>();
        var window = GetLiveWindow(curTime);

        var query = EntityQueryEnumerator<KsSensorContactPoolComponent, TransformComponent>();
        while (query.MoveNext(out var poolGrid, out var pool, out var poolXform))
        {
            pruneRecords.Clear();

            // The pool rides a grid; its own sensors (if any) can vet its ghosts.
            var poolMapId = poolXform.MapID;
            var ownSensors = _operationalSensorsByGrid.GetValueOrDefault(poolGrid);

            foreach (var (target, record) in pool.Contacts)
            {
                // A deleted grid can never be re-detected; without this it would haunt
                // every linked pool forever.
                if (Deleted(record.TargetGrid))
                {
                    pruneRecords.Add(target);
                    continue;
                }

                var isLive = window.IsLive(record);

                // Look and it's gone: a memory ghost never times out on its own, it
                // persists until we can prove it wrong. If one of our own sensors now
                // plainly sees the spot the contact was last at (in range, clear line of
                // sight) and still detects nothing there, the target has moved or died. A
                // still-present target would have been re-seen by this same tick's sweep
                // and would read as live here, so only genuinely vacated spots get here.
                //
                // We tombstone rather than delete: a linked ally may still be relaying
                // this contact, and deleting it outright would let the datalink re-ingest
                // re-create it every tick, thrash pool.Changed and re-push every console
                // forever. Keeping the record lets the ingest's freshness guards no-op it;
                // it stays hidden and unbroadcast until a newer sighting revives it.
                if (!isLive
                    && ownSensors != null
                    && record.MapId == poolMapId
                    && IsSpotConfirmedEmpty(ownSensors, record.TargetGrid, poolMapId, record.WorldPosition))
                {
                    if (!record.IsTombstoned)
                    {
                        record.WasLive = false;
                        pool.Changed = true;
                    }

                    record.ConfirmedGoneAt = curTime;
                    // Still edge-detect the emitter log here: confirming the spot empty on
                    // the very tick the emitter track went stale must not swallow its
                    // "went silent" line.
                    UpdateEmitterLive(pool, record, window);
                    continue;
                }

                PruneSources(record, curTime);

                // Liveness is time-derived: a contact silently decays from a live track
                // to a memory ghost as its last sighting ages, mutating nothing else in
                // the pool. Without flagging the flip, the tick's change-gated push would
                // never fire and consoles would keep drawing a stale live track
                // indefinitely (a ghost only leaves on a confirmed-empty spot or a
                // deleted grid).
                if (isLive != record.WasLive)
                {
                    record.WasLive = isLive;
                    pool.Changed = true;
                }

                UpdateEmitterLive(pool, record, window);
            }

            foreach (var target in pruneRecords)
            {
                // A pruned emitter track (its grid died) still deserves its log line;
                // the edge detector will never see this record again.
                if (pool.Contacts.TryGetValue(target, out var pruned) && pruned.WasEmitterLive)
                    AppendEmissionLog(pool, KsEmissionLogKind.EmitterSilent, pruned.Designation, pruned.KnownName);

                pool.Contacts.Remove(target);
                pool.Changed = true;
            }
        }
    }

    /// <summary>
    ///     Edge-detects whether a contact counts as a live emitter track (any live
    ///         emitter-class source) and logs the transitions on the pool's emission log.
    ///         Runs off the pool's own knowledge, so a relayed ELINT track logs exactly
    ///         like an own-sensor one and nothing unheard ever reaches the log.
    /// </summary>
    private void UpdateEmitterLive(KsSensorContactPoolComponent pool, KsContactRecord record, KsLiveWindow window)
    {
        var emitterLive = false;
        foreach (var source in record.Sources.Values)
        {
            if (KsContactRules.IsEmitterClass(source.Type) && window.IsLive(source))
            {
                emitterLive = true;
                break;
            }
        }

        if (emitterLive == record.WasEmitterLive)
            return;

        record.WasEmitterLive = emitterLive;
        AppendEmissionLog(pool,
            emitterLive ? KsEmissionLogKind.EmitterNew : KsEmissionLogKind.EmitterSilent,
            record.Designation,
            record.KnownName);
    }

    /// <summary>
    ///     Rebuilds <see cref="_operationalSensorsByGrid"/> for this expiry pass in one
    ///         pass over the sensors, sparing the ghost check from re-scanning every
    ///         sensor per pool.
    /// </summary>
    private void GatherOperationalSensors()
    {
        _operationalSensorsByGrid.Clear();

        var query = EntityQueryEnumerator<KsSensorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var sensor, out var xform))
        {
            if (xform.GridUid is not { } gridUid)
                continue;

            if (!IsSensorOperational((uid, sensor, xform)))
                continue;

            if (!_operationalSensorsByGrid.TryGetValue(gridUid, out var list))
            {
                list = new List<Entity<KsSensorComponent>>();
                _operationalSensorsByGrid[gridUid] = list;
            }

            list.Add((uid, sensor));
        }
    }

    /// <summary>
    ///     Whether any of the grid's own sensors currently has a clear, in-range view of
    ///         <paramref name="worldPos"/>, i.e. it would have detected a target sitting
    ///         there. Asks each sensor's behavior system with
    ///         <see cref="KsSensorPointVisibleEvent"/> so the answer uses the exact
    ///         line-of-sight the sensor detects with.
    /// </summary>
    private bool IsSpotConfirmedEmpty(List<Entity<KsSensorComponent>> sensors, EntityUid targetGrid, MapId mapId, Vector2 worldPos)
    {
        foreach (var sensor in sensors)
        {
            var ev = new KsSensorPointVisibleEvent(sensor, targetGrid, mapId, worldPos);
            RaiseLocalEvent(sensor.Owner, ref ev);

            if (ev.Visible)
                return true;
        }

        return false;
    }

    #endregion

    #region Console snapshots

    [SubscribeLocalEvent]
    private void OnCollectNavContacts(ref KsCollectNavContactsEvent ev)
    {
        if (ev.Grid is not { } gridUid)
            return;

        // Contacts need a pool; coverage does not (a sensor with nothing in sight still
        // draws its empty field of view).
        if (TryComp<KsSensorContactPoolComponent>(gridUid, out var pool))
        {
            ev.Contacts = GetContactStates(gridUid, pool);

            // Copied, not shared: BUI state serialization is deferred, and the pool's
            // ring mutates every tick.
            if (pool.EmissionLog.Count > 0)
                ev.EmissionLog = new List<KsEmissionLogEntry>(pool.EmissionLog);

            if ((pool.LifeSigns.Count > 0 || pool.LifeSignFloaters.Count > 0)
                && pool.LifeSignsMapId == Transform(gridUid).MapID)
            {
                ev.LifeSigns = BuildLifeSignStates(pool, ev.Contacts);
            }
        }

        ev.Regions = BuildSensorRegions(gridUid);

        ev.Jammed = IsGridJammed(gridUid);
        (ev.HasRadar, ev.RadarActive) = GridRadarState(gridUid);
        (ev.HasJammer, ev.JammerActive) = GridJammerState(gridUid);
        ev.HasElint = GridHasElint(gridUid);
        ev.HasRwr = GridHasRwr(gridUid);

        // Emission truth, not the toggles: an unpowered radar left switched on
        // reports RadarActive without actually deafening the ELINT.
        ev.ElintDeaf = ev.HasElint && IsGridEmitting(gridUid);
    }

    /// <summary>
    ///     The wire carries bare positions, never identity. Aboard dots ship only for
    ///         Exact-quality contacts the snapshot carries: gating client-side would
    ///         let a modified client read the crew layout of a withheld hull.
    /// </summary>
    private List<KsLifeSignState>? BuildLifeSignStates(KsSensorContactPoolComponent pool, List<KsSensorContactState>? contacts)
    {
        var states = new List<KsLifeSignState>();

        if (pool.LifeSigns.Count > 0 && contacts != null)
        {
            var shown = new HashSet<NetEntity>(contacts.Count);
            foreach (var contact in contacts)
            {
                if (contact.Quality == KsPositionQuality.Exact)
                    shown.Add(contact.Grid);
            }

            foreach (var (grid, offsets) in pool.LifeSigns)
            {
                // TargetNet, not GetNetEntity: the grid may have died since the sweep.
                if (!pool.Contacts.TryGetValue(grid, out var record) || !shown.Contains(record.TargetNet))
                    continue;

                foreach (var offset in offsets)
                    states.Add(new KsLifeSignState(record.TargetNet, offset));
            }
        }

        foreach (var pos in pool.LifeSignFloaters.Values)
            states.Add(new KsLifeSignState(null, pos));

        return states.Count > 0 ? states : null;
    }

    /// <summary>
    ///     Collects the drawable coverage fans of every operational sensor on the grid,
    ///         converted to grid-local points so the client redraws them smoothly as the
    ///         ship moves. Cached per tick so several consoles on one grid don't each pay
    ///         for the occluder ray casts.
    /// </summary>
    private List<KsSensorRegionState>? BuildSensorRegions(EntityUid gridUid)
    {
        if (_regionCache.TryGetValue(gridUid, out var cached) && cached.Tick == _timing.CurTick)
            return cached.Regions;

        List<KsSensorRegionState>? regions = null;
        var invMatrix = _transform.GetInvWorldMatrix(gridUid);
        var gridNet = GetNetEntity(gridUid);

        regions = CollectSensorFans(gridUid, gridNet, invMatrix, relayed: false, regions);
        regions = BuildJammerRegions(gridUid, gridNet, invMatrix, relayed: false, regions);

        // Datalinked allies' coverage, for the sector map's network picture. The apexes
        // go through the SAME console-grid inverse matrix, so relayed cones arrive
        // framed against the console grid like own ones: the ally's grid can be beyond
        // PVS, where the client could never resolve its transform itself. Between
        // pushes a relayed apex therefore rides the console grid, not the ally, which
        // is acceptable at the sensor-tick cadence (the same freeze contacts have).
        if (_coverageLinks.TryGetValue(gridUid, out var allies))
        {
            var mapId = Transform(gridUid).MapID;

            foreach (var ally in allies)
            {
                if (TerminatingOrDeleted(ally) || Transform(ally).MapID != mapId)
                    continue;

                regions = CollectSensorFans(ally, gridNet, invMatrix, relayed: true, regions);
                regions = BuildJammerRegions(ally, gridNet, invMatrix, relayed: true, regions);
            }
        }

        _regionCache[gridUid] = (_timing.CurTick, regions);
        EnsureComp<KsSensorPushYawComponent>(gridUid).Yaw = _transform.GetWorldRotation(gridUid).Theta;
        return regions;
    }

    /// <summary>
    ///     Whether any grid watched at its last region build has yawed past
    ///         <see cref="YawPushEpsilon"/> since. Every checked-off entry is dropped:
    ///         a still-watched grid is re-recorded by the push this forces, and a
    ///         no-longer-watched one stops forcing traffic after this one shot.
    /// </summary>
    private bool WatchedGridYawed()
    {
        var yawed = false;
        _yawScratch.Clear();

        var watchedQuery = AllEntityQuery<KsSensorPushYawComponent>();
        while (watchedQuery.MoveNext(out var grid, out var pushYawComponent))
        {
            var rotation = _transform.GetWorldRotation(grid);
            if (Math.Abs(Angle.ShortestDistance(new Angle(pushYawComponent.Yaw), rotation).Theta) > YawPushEpsilon)
            {
                yawed = true;
                _yawScratch.Add(grid);
            }
        }

        foreach (var grid in _yawScratch)
            RemComp<KsSensorPushYawComponent>(grid);

        return yawed;
    }

    /// <summary>
    ///     Appends the coverage fans of every operational, coverage-showing sensor on
    ///         <paramref name="sourceGrid"/>, with points transformed by
    ///         <paramref name="invMatrix"/> (the CONSOLE grid's inverse world matrix)
    ///         and filed against <paramref name="fileAs"/> (the console's grid). For
    ///         the console's own grid the two coincide; for a datalinked ally only the
    ///         sweep source differs and <paramref name="relayed"/> marks the cone.
    /// </summary>
    private List<KsSensorRegionState>? CollectSensorFans(EntityUid sourceGrid, NetEntity fileAs, Matrix3x2 invMatrix, bool relayed, List<KsSensorRegionState>? regions)
    {
        var query = EntityQueryEnumerator<KsSensorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var sensor, out var xform))
        {
            if (xform.GridUid != sourceGrid || !sensor.ShowCoverage)
                continue;

            if (!IsSensorOperational((uid, sensor, xform)))
                continue;

            if (!_fanCache.TryGetValue(uid, out var fan) || fan.Tick != _timing.CurTick)
            {
                var ev = new KsSensorCoverageEvent((uid, sensor));
                RaiseLocalEvent(uid, ref ev);
                fan = (_timing.CurTick, ev.WorldPoints, ev.Emitting);
                _fanCache[uid] = fan;
            }

            if (fan.World is not { Count: > 1 } world)
                continue;

            // Apex grid-local so the fan rides the ship; the boundary as world-oriented
            // offsets from the apex, because the rays are cast at world-fixed angles:
            // a spinning ship must not carry its occlusion notches around with the
            // hull. The client recombines them against its live transforms each frame.
            var points = new List<Vector2>(world.Count) { Vector2.Transform(world[0], invMatrix) };
            for (var i = 1; i < world.Count; i++)
                points.Add(world[i] - world[0]);

            regions ??= new();
            regions.Add(new KsSensorRegionState
            {
                Grid = fileAs,
                Sensor = GetNetEntity(uid),
                Type = sensor.Type,
                // An actively-emitting behavior marks its cone on the coverage event
                // (radar: on == emitting), so the "you are lit up" pulse rides the
                // behavior component rather than the classification enum.
                Emitting = fan.Emitting,
                Relayed = relayed,
                WorldOffsets = true,
                Points = points,
            });
        }

        return regions;
    }

    private List<KsSensorContactState> GetContactStates(EntityUid gridUid, KsSensorContactPoolComponent pool)
    {
        if (_pushContacts == null)
            return BuildContactStates(gridUid, pool);

        if (!_pushContacts.TryGetValue(gridUid, out var states))
            _pushContacts[gridUid] = states = BuildContactStates(gridUid, pool);

        return states;
    }

    private List<KsSensorContactState> BuildContactStates(EntityUid gridUid, KsSensorContactPoolComponent pool)
    {
        var states = new List<KsSensorContactState>(pool.Contacts.Count);
        var viewer = new Viewer(gridUid, pool, Transform(gridUid).MapID, GetLiveWindow(_timing.CurTime));
        var focusProgress = CollectFocusProgress(gridUid);

        foreach (var record in pool.Contacts.Values)
        {
            if (record.TargetGrid == gridUid || !IsCharted(record, viewer.MapId))
                continue;

            // Defensive: a sourceless record has no provenance and no real tier, so
            // it must never surface (the ingest hop-limit guard prevents minting one;
            // this stops any future path from drawing a phantom default-tier blip).
            if (KsContactRules.PickWinningSource(record, viewer.Window) is not { } winner)
                continue;

            var state = BuildContactState(viewer, record, winner);
            if (focusProgress != null && focusProgress.TryGetValue(record.TargetGrid, out var progress))
            {
                state.Focused = true;
                state.AnalysisProgress = progress;
            }

            states.Add(state);
        }

        return states;
    }

    /// <summary>
    ///     Whether a console on that map lists the contact. One our own sensors confirmed gone stays in the
    ///         pool only to fend off stale relays. One charted on another map stays in memory, but its
    ///         coordinates mean nothing here.
    /// </summary>
    private static bool IsCharted(KsContactRecord record, MapId mapId)
    {
        return !record.IsTombstoned && record.MapId == mapId;
    }

    /// <summary>
    ///     The winning source dictates the contact's tier (colour), render shape and velocity, so a
    ///         heading-hiding source never erases motion a revealing one reported. The name is sticky,
    ///         so a nameless IRST track still shows one an earlier visual pass learned.
    /// </summary>
    private KsSensorContactState BuildContactState(Viewer viewer, KsContactRecord record, KsSourceRecord winner)
    {
        var (band, pattern) = KsContactRules.PickEmissionIdentity(record);

        // Security invariant: a Bearing-quality state carries NO position block. It's left empty
        // here, not hidden client-side, because the client cannot render what it never receives.
        var state = new KsSensorContactState
        {
            Grid = record.TargetNet,
            Name = record.KnownName,
            Live = viewer.Window.IsLive(record),
            LastSeen = record.LastSeen,
            RenderMode = KsContactRenderMode.Blip,
            Type = winner.Type,
            Quality = KsContactRules.GetShownQuality(record, viewer.Window),
            Intel = BuildIntel(record),
            Sources = BuildSources(record),
            Designation = record.Designation,
            Band = band,
            Pattern = pattern,
            // The emission-log edge detector's current state, not a re-derivation: the
            // wire flag and the log lines must never disagree about whether an emitter is
            // being heard right now.
            EmitterLive = record.WasEmitterLive,
        };

        if (state.Quality == KsPositionQuality.Bearing)
            AddStrobe(state, viewer, record);
        else
            AddPosition(state, record, winner);

        return state;
    }

    private static void AddPosition(KsSensorContactState state, KsContactRecord record, KsSourceRecord winner)
    {
        // A revealed position releases the strobe-anchor pin: after the client has
        // legitimately seen the fix, a later re-bearing from a new anchor teaches
        // it nothing it was not shown.
        record.StrobeGrid = null;

        state.WorldPosition = record.WorldPosition;
        state.Rotation = record.Rotation;
        // From the winning source, not the record: only that source's own
        // reveal-velocity gating decides what heading the console draws.
        state.LinearVelocity = winner.LinearVelocity;
        state.Static = record.Static;
        state.RenderMode = winner.RenderMode;
        state.LocalBounds = record.LocalBounds;
        state.LocalCenter = record.LocalCenter;
        // The heard-emission product survives the fix: closing in and
        // earning a position must not read back as SIGNAL loss.
        state.SignalStrength = KsContactRules.PickHeardSignal(record);
    }

    /// <summary>
    ///     Adds the ONE bearing strobe a Bearing-quality contact may show, or none: then the contact is roster-only.
    ///         Security invariant: two true centrelines from distinct origins intersect at the
    ///         withheld position, so multi-source bearings live server-side only; the
    ///         moment two of them pass the baseline test the contact IS Exact and the
    ///         plot may show the fix instead.
    ///     The anchor is PINNED per contact (<see cref="KsContactRecord.StrobeGrid"/>):
    ///         once a strobe has been shown from one measuring grid, no other grid's
    ///         centreline is ever shown for the same still-Bearing contact, or the two
    ///         rays observed over time would intersect at a static target's withheld
    ///         position, sidestepping the triangulation baseline gate. The pin is
    ///         released when the contact goes Exact: the fix was legitimately shown, so
    ///         a fresh anchor afterwards adds nothing. With nothing to show it stays, or the
    ///         next snapshot could re-anchor at a different grid.
    /// </summary>
    private void AddStrobe(KsSensorContactState state, Viewer viewer, KsContactRecord record)
    {
        if (PickStrobeSource(viewer, record, out var origin) is not { } source)
            return;

        record.StrobeGrid = source.SourceGridNet;

        // The strobe's own strength, so the panel and the drawn wedge agree.
        var strength = KsContactRules.QuantizeSignal(source.SignalStrength);
        state.SignalStrength = strength;
        state.Stability = ClassifyStability(source);
        state.Bearing = new KsBearingLine(source.SourceGridNet, origin, source.Bearing, source.BearingAccuracy, strength, source.LastSeen);
    }

    /// <summary>
    ///     The viewing grid's own freshest bearing wins; otherwise the lowest-hop
    ///         freshest relay whose measuring ally may be shown.
    /// </summary>
    private KsSourceRecord? PickStrobeSource(Viewer viewer, KsContactRecord record, out Vector2 origin)
    {
        var gridNet = GetNetEntity(viewer.Grid);
        KsSourceRecord? best = null;
        origin = default;

        foreach (var source in record.Sources.Values)
        {
            if (source.Quality != KsPositionQuality.Bearing
                || record.StrobeGrid != null && source.SourceGridNet != record.StrobeGrid
                || best != null && !IsBetterStrobe(source, best, gridNet))
                continue;

            var sourceOrigin = source.BearingOrigin;
            if (source.SourceGridNet != gridNet && !TryGetShownAllyPosition(viewer, source.SourceGridNet, out sourceOrigin))
                continue;

            best = source;
            origin = sourceOrigin;
        }

        return best;
    }

    private static bool IsBetterStrobe(KsSourceRecord source, KsSourceRecord best, NetEntity gridNet)
    {
        var own = source.SourceGridNet == gridNet;
        if (own != (best.SourceGridNet == gridNet))
            return own;

        if (!own && source.Hops != best.Hops)
            return source.Hops < best.Hops;

        return source.LastSeen > best.LastSeen;
    }

    /// <summary>
    ///     The apex of a relayed strobe is the position WE know for the measuring
    ///         ally (its datalink self-report), never the ally's true measured origin:
    ///         our record of the ally may be staler than its relayed bearing, and
    ///         anchoring the wedge at the fresher truth would hand the viewer the ally's
    ///         real position. The same rule demands the ally's own shown quality be
    ///         Exact: every pool record holds the truth, so an ally we merely bearing-know
    ///         (say, our ELINT hearing an announce-nothing relay ship's radar) has an
    ///         accurate WorldPosition its own contact state deliberately withholds, and
    ///         anchoring there would leak it. No revealable ally position, no strobe.
    /// </summary>
    private bool TryGetShownAllyPosition(Viewer viewer, NetEntity allyNet, out Vector2 position)
    {
        position = default;

        if (!TryGetEntity(allyNet, out var ally)
            || !viewer.Pool.Contacts.TryGetValue(ally.Value, out var record)
            || !IsCharted(record, viewer.MapId)
            || KsContactRules.GetShownQuality(record, viewer.Window) != KsPositionQuality.Exact)
            return false;

        position = record.WorldPosition;
        return true;
    }

    /// <summary>
    ///     Whose consoles a picture is for, and what decides what they may show.
    /// </summary>
    private readonly record struct Viewer(EntityUid Grid, KsSensorContactPoolComponent Pool, MapId MapId, KsLiveWindow Window);

    /// <summary>
    ///     The viewing grid's ELINT focus state, keyed by focused target grid: the best
    ///         analysis progress across the grid's arrays. Null when nothing on the grid
    ///         is focusing (the common case, so no allocation).
    /// </summary>
    private Dictionary<EntityUid, float>? CollectFocusProgress(EntityUid gridUid)
    {
        Dictionary<EntityUid, float>? result = null;

        var query = EntityQueryEnumerator<KsElintComponent, TransformComponent>();
        while (query.MoveNext(out _, out var elint, out var xform))
        {
            if (xform.GridUid != gridUid || elint.FocusTarget is not { } target || Deleted(target))
                continue;

            result ??= new Dictionary<EntityUid, float>();
            if (!result.TryGetValue(target, out var best) || elint.FocusProgress > best)
                result[target] = elint.FocusProgress;
        }

        return result;
    }

    /// <summary>
    ///     Classifies the strobe source's bearing drift from its last two measurements:
    ///         at or under the drift-threshold CVar reads STABLE, above it DRIFTING, no
    ///         history UNKNOWN.
    /// </summary>
    private KsBearingStability ClassifyStability(KsSourceRecord source)
    {
        if (source.PrevBearingAt == TimeSpan.MinValue || source.LastSeen <= source.PrevBearingAt)
            return KsBearingStability.Unknown;

        var dt = (source.LastSeen - source.PrevBearingAt).TotalSeconds;
        var rate = Math.Abs(Angle.ShortestDistance(source.PrevBearing, source.Bearing).Degrees) / dt;
        return rate <= _driftThreshold ? KsBearingStability.Stable : KsBearingStability.Drifting;
    }

    private List<(ProtoId<KsSensorIntelPrototype>, KsIntelReadout)> BuildIntel(KsContactRecord record)
    {
        var result = new List<(ProtoId<KsSensorIntelPrototype>, KsIntelReadout)>();

        // Sticky readouts persist as last-known values, so a field a visual pass resolved
        // stays visible under IRST-only tracking. Non-sticky readouts come from the
        // current sources (freshest wins) and clear once none reports them.
        foreach (var (intel, known) in record.KnownIntel)
            result.Add((intel, known.Value));

        var merged = new Dictionary<ProtoId<KsSensorIntelPrototype>, (TimeSpan Seen, KsIntelReadout Value)>();
        foreach (var source in record.Sources.Values)
        {
            if (source.Intel == null)
                continue;

            foreach (var (intel, value) in source.Intel)
            {
                // Sticky keys are served from KnownIntel above; never from a source.
                if (record.KnownIntel.ContainsKey(intel)
                    || ProtoMan.TryIndex(intel, out var proto) && proto.Sticky)
                    continue;

                if (!merged.TryGetValue(intel, out var existing) || source.LastSeen > existing.Seen)
                    merged[intel] = (source.LastSeen, value);
            }
        }

        foreach (var (intel, entry) in merged)
        {
            result.Add((intel, entry.Value));
        }

        result.Sort((a, b) =>
        {
            var orderA = ProtoMan.TryIndex(a.Item1, out var protoA) ? protoA.Order : 0;
            var orderB = ProtoMan.TryIndex(b.Item1, out var protoB) ? protoB.Order : 0;
            return orderA != orderB ? orderA.CompareTo(orderB) : string.Compare(a.Item1.Id, b.Item1.Id, StringComparison.Ordinal);
        });

        return result;
    }

    private static List<KsContactSource> BuildSources(KsContactRecord record)
    {
        var result = new List<KsContactSource>(record.Sources.Count);

        foreach (var source in record.Sources.Values)
        {
            result.Add(new KsContactSource(source.SensorNet, source.SensorName, source.SourceGridNet, source.SourceGridName, source.Hops, source.LastSeen, source.Type, source.Quality));
        }

        // Own sensors first, then freshest.
        result.Sort((a, b) => a.Hops != b.Hops ? a.Hops.CompareTo(b.Hops) : b.LastSeen.CompareTo(a.LastSeen));
        return result;
    }

    #endregion
}
