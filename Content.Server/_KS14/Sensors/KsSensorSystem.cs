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
    [Dependency] private KsEmissionSystem _emissions = default!;
    [Dependency] private KsContactPoolSystem _contactPools = default!;
    [Dependency] private KsContactExpirySystem _contactExpiry = default!;

    /// <summary>
    ///     Global sensor tick: all sensors, datalinks and console pushes run on this
    ///         cadence. Backed by <see cref="KsCCVars.SensorsUpdateInterval"/>.
    /// </summary>
    private TimeSpan _updateInterval;

    /// <summary>
    ///     Bearing drift rate (deg/s) above which a track reads DRIFTING.
    ///         Backed by <see cref="KsCCVars.SensorsDriftThreshold"/>.
    /// </summary>
    private float _driftThreshold;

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
        Subs.CVar(_cfg, KsCCVars.SensorsDriftThreshold, v => _driftThreshold = v, invokeImmediately: true);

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

        // Drop last tick's coverage caches so they can never accumulate entries for
        // grids/sensors since deleted. They only need to dedupe region builds across
        // the consoles pushed within a single tick.
        _regionCache.Clear();
        _fanCache.Clear();

        // Must precede every sweep: ELINT reads the registry, and jamming has to suppress
        // a radar's detections on the same tick it lands.
        _emissions.Rebuild();

        RunSweeps(curTime);
        RunDatalink(curTime);
        // Outside RunDatalink: its no-transmitters early return must still let a
        // dead network push its receivers one last clear.
        MarkCoverageLinkChanges();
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
                _contactPools.Ingest(pool, rxGrid, snapshots[tx.Uid], tx.Comp.HopLimit, curTime);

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
                _contactPools.MarkChanged(rxGrid);
        }

        foreach (var rxGrid in _lastCoverageLinks.Keys)
        {
            if (!_coverageLinks.ContainsKey(rxGrid))
                _contactPools.MarkChanged(rxGrid);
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
                        _contactPools.MarkChanged(rxGrid);
                }
            }
            // A NEW source needs no mark (the link diff above covered it), only a base.

            _lastLinkPose[txGrid] = (pos, rot);
        }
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
                SensorName = _contactPools.GetSensorName(transmitterUid),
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
            _contactPools.LearnIntel(selfRecord, selfSource.Intel, curTime, selfSource.Name);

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

        ev.Jammed = _emissions.IsGridJammed(gridUid);
        (ev.HasRadar, ev.RadarActive) = _emissions.GridRadarState(gridUid);
        (ev.HasJammer, ev.JammerActive) = _emissions.GridJammerState(gridUid);
        ev.HasElint = _emissions.GridHasElint(gridUid);
        ev.HasRwr = _emissions.GridHasRwr(gridUid);

        // Emission truth, not the toggles: an unpowered radar left switched on
        // reports RadarActive without actually deafening the ELINT.
        ev.ElintDeaf = ev.HasElint && _emissions.IsGridEmitting(gridUid);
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

    /// <summary>
    ///     Appends the operational jammer cones of <paramref name="gridUid"/> to
    ///         <paramref name="regions"/>, so the jammer's own console can aim its slice.
    ///         Unlike a sensor fan this is a plain directional pie slice with no occlusion:
    ///         jamming ignores line of sight, so the drawn cone does too. As with
    ///         <c>CollectSensorFans</c>, the transform and filing grid belong to the
    ///         CONSOLE, so a datalinked ally's slice (<paramref name="relayed"/>) still
    ///         arrives console-grid-local.
    /// </summary>
    private List<KsSensorRegionState>? BuildJammerRegions(EntityUid gridUid, NetEntity gridNet, Matrix3x2 invMatrix, bool relayed, List<KsSensorRegionState>? regions)
    {
        // A suppressed jammer emits nothing, so drawing its wedge would show the crew a
        // coverage area they do not have.
        if (_emissions.IsGridJammerSuppressed(gridUid))
            return regions;

        var query = EntityQueryEnumerator<KsJammerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var jammer, out var xform))
        {
            if (xform.GridUid != gridUid || !jammer.ShowCoverage)
                continue;

            if (!_emissions.IsJammerOperational((uid, jammer, xform)))
                continue;

            if (!_fanCache.TryGetValue(uid, out var fan) || fan.Tick != _timing.CurTick)
            {
                fan = (_timing.CurTick, BuildJammerCone((uid, jammer), xform), true);
                _fanCache[uid] = fan;
            }

            if (fan.World is not { Count: > 2 } world)
                continue;

            var local = new List<Vector2>(world.Count);
            foreach (var p in world)
                local.Add(Vector2.Transform(p, invMatrix));

            regions ??= new();
            regions.Add(new KsSensorRegionState
            {
                Grid = gridNet,
                Sensor = GetNetEntity(uid),
                Type = KsSensorType.Jammer,
                Emitting = true,
                Relayed = relayed,
                Points = local,
            });
        }

        return regions;
    }

    /// <summary>
    ///     A jammer's pie-slice cone in world space: apex at the mount, an arc of radius
    ///         <see cref="KsJammerComponent.JammingPower"/> spanning
    ///         [facing - HalfAngle, facing + HalfAngle] about the mount's rotation.
    ///     The apex is duplicated at index 0/1 and repeated at the end so the client's
    ///         boundary LineStrip (which skips index 0) traces apex -> arc -> apex, i.e.
    ///         both radial edges close the slice, while the triangle-fan fill still uses
    ///         index 0 as its centre.
    /// </summary>
    private List<Vector2>? BuildJammerCone(Entity<KsJammerComponent> jammer, TransformComponent xform)
    {
        if (xform.MapID == MapId.Nullspace)
            return null;

        var origin = _transform.GetWorldPosition(xform);
        var facing = _transform.GetWorldRotation(xform).Theta;
        var half = jammer.Comp.HalfAngle * Math.PI / 180.0;
        var reach = jammer.Comp.JammingPower;
        var rays = Math.Clamp(jammer.Comp.CoverageRays, 4, 360);

        // apex (fan centre) + apex (boundary start), then the arc, then apex (close).
        var points = new List<Vector2>(rays + 4) { origin, origin };

        for (var i = 0; i <= rays; i++)
        {
            var theta = facing - half + 2.0 * half * i / rays;
            var dir = new Vector2(MathF.Cos((float) theta), MathF.Sin((float) theta));
            points.Add(origin + dir * reach);
        }

        points.Add(origin);
        return points;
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
        var viewer = new Viewer(gridUid, pool, Transform(gridUid).MapID, _contactPools.GetLiveWindow(_timing.CurTime));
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
