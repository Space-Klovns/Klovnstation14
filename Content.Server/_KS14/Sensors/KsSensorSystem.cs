using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Server._KS14.Sensors.Behaviors;
using Content.Server._KS14.Sensors.Consoles;
using Content.Server._KS14.Sensors.Contacts;
using Content.Server._KS14.Sensors.Datalink;
using Content.Server._KS14.Sensors.Emissions;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Sensors;
using Content.Shared.Atmos;
using Content.Shared.Examine;
using Content.Shared.Maps;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Sensors;

/// <summary>
///     The sensor framework's one global tick, which has every other system of it take its turn, and the sensors
///         themselves: which of them work, and the sweep that files what they detect. Everything is evaluated on
///         the same tick by design.
/// </summary>
public sealed partial class KsSensorSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsDatalinkSystem _datalinks = default!;
    [Dependency] private KsEmissionSystem _emissions = default!;
    [Dependency] private KsSensorConsoleSystem _consoles = default!;
    [Dependency] private KsSensorCoverageSystem _coverage = default!;
    [Dependency] private KsContactPoolSystem _contactPools = default!;
    [Dependency] private KsContactExpirySystem _contactExpiry = default!;

    /// <summary>
    ///     Global sensor tick: all sensors, datalinks and console pushes run on this
    ///         cadence. Backed by <see cref="KsCCVars.SensorsUpdateInterval"/>.
    /// </summary>
    public TimeSpan UpdateInterval { get; private set; }

    private TimeSpan _nextTick;

    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, KsCCVars.SensorsUpdateInterval, v => UpdateInterval = TimeSpan.FromSeconds(v), invokeImmediately: true);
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
        _nextTick = curTime + UpdateInterval;

        _coverage.ClearCaches();

        // Must precede every sweep: ELINT reads the registry, and jamming has to suppress
        // a radar's detections on the same tick it lands.
        _emissions.Rebuild();

        RunSweeps(curTime);
        _datalinks.Exchange(curTime);
        _contactExpiry.Expire(curTime);

        _consoles.PushChanges();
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

            FileDetections((uid, sensor, xform), (gridUid, pool), ev.Detections, curTime);
        }
    }

    private void FileDetections(
        Entity<KsSensorComponent, TransformComponent> sensor,
        Entity<KsSensorContactPoolComponent> pool,
        List<KsSensorDetection> detections,
        TimeSpan curTime)
    {
        if (detections.Count == 0)
            return;

        // What every source of this sweep has in common.
        var template = new KsSourceRecord
        {
            Sensor = sensor.Owner,
            SensorNet = GetNetEntity(sensor.Owner),
            SensorName = _contactPools.GetSensorName(sensor.Owner),
            SourceGridNet = GetNetEntity(pool.Owner),
            SourceGridName = Name(pool.Owner),
            Hops = 0,
            LastSeen = curTime,
        };
        var sensorPosition = _transform.GetWorldPosition(sensor.Comp2);

        foreach (var detection in detections)
        {
            if (detection.TargetGrid == pool.Owner)
                continue;

            // Velocity gating is central: a sensor that hides heading zeroes the
            // velocity once here so nothing downstream ever sees the real motion. The
            // zeroed value lands on this source's own KsSourceRecord, so it binds only
            // contacts this sensor wins and cannot erase a co-tracking sensor's honest
            // reading.
            var effective = sensor.Comp1.RevealVelocity
                ? detection
                : detection with { LinearVelocity = Vector2.Zero };

            var source = BuildSource(template, sensor.Comp1, effective);
            if (source.Quality == KsPositionQuality.Bearing)
                FreezeBearing(source, sensor.Comp1, effective, sensorPosition, FindSource(pool.Comp, detection.TargetGrid, sensor.Owner));

            _contactPools.MergeDetection(pool.Comp, effective, source, sensor.Comp2.MapID);
        }
    }

    private static KsSourceRecord BuildSource(KsSourceRecord template, KsSensorComponent sensor, KsSensorDetection detection)
    {
        return template with
        {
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
            // Mirrors the tier override: the sensor's YAML default unless this one detection says otherwise.
            Quality = detection.QualityOverride ?? sensor.ResolvesPosition,
            Name = sensor.ProvidesName && !detection.Obscured ? detection.Name : null,
            Intel = detection.Intel,
            LinearVelocity = detection.LinearVelocity,
            Band = detection.Band,
            Pattern = detection.Pattern,
        };
    }

    private static KsSourceRecord? FindSource(KsSensorContactPoolComponent pool, EntityUid targetGrid, EntityUid sensorUid)
    {
        return pool.Contacts.TryGetValue(targetGrid, out var record)
            ? record.Sources.GetValueOrDefault(sensorUid)
            : null;
    }

    /// <summary>
    ///     Adds the measured ray to a new source, frozen at sweep time (see <see cref="KsSourceRecord.BearingOrigin"/>):
    ///         apex at the sensor mount, direction toward the target's true position.
    /// </summary>
    private static void FreezeBearing(KsSourceRecord source, KsSensorComponent sensor, KsSensorDetection detection, Vector2 sensorPosition, KsSourceRecord? previous)
    {
        var delta = detection.WorldPosition - sensorPosition;
        source.BearingOrigin = sensorPosition;
        source.Bearing = Math.Atan2(delta.Y, delta.X);
        source.BearingAccuracy = sensor.BearingAccuracy;
        source.TriangulateMinBaseline = sensor.TriangulateMinBaseline;
        source.SignalStrength = detection.SignalStrength;

        // Roll this sensor's previous bearing of the same contact forward so
        // the snapshot builder can classify drift from the last two
        // measurements. Same-tick duplicates (two radars on one emitter grid)
        // keep the first detection, so only a genuinely older
        // measurement becomes history.
        if (previous is not { Quality: KsPositionQuality.Bearing } || previous.LastSeen >= source.LastSeen)
            return;

        source.PrevBearing = previous.Bearing;
        source.PrevBearingAt = previous.LastSeen;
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
