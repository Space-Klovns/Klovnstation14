using System.Numerics;
using Content.Server._KS14.Sensors.Datalink;
using Content.Server._KS14.Sensors.Emissions;
using Content.Shared._KS14.Sensors;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Sensors.Consoles;

/// <summary>
///     What a grid's consoles draw of the area covered: the fans of its own sensors, the slices of its jammers, and those
///         of the allies whose datalink it hears.
/// </summary>
public sealed partial class KsSensorCoverageSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private KsDatalinkSystem _datalinks = default!;
    [Dependency] private KsEmissionSystem _emissions = default!;
    [Dependency] private KsSensorSystem _sensors = default!;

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
    private readonly Dictionary<EntityUid, (GameTick Tick, Fan Fan)> _fanCache = new();

    /// <summary>Yaw delta (radians, ~0.06 degrees) past which a watched grid's rotation forces a push. Measured against the LAST PUSH, so a slow roll still accumulates into one.</summary>
    private const double YawPushEpsilon = 0.001;

    /// <summary>
    ///     How far, in metres, a watched grid may move before its coverage is worked out again.
    /// </summary>
    private const float MovePushDistance = 0.5f;

    /// <summary>
    ///     How old a watched grid's coverage may get. Nothing says when a door or a passing hull changes it.
    /// </summary>
    public static readonly TimeSpan MaxCoverageAge = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     Drops last tick's coverage, so it can never accumulate entries for
    ///         grids/sensors since deleted. It only needs to be shared by
    ///         the consoles pushed within a single tick.
    /// </summary>
    public void ClearCaches()
    {
        _regionCache.Clear();
        _fanCache.Clear();
    }

    /// <summary>
    ///     The coverage shown on a grid's consoles, or null when there is none.
    /// </summary>
    public List<KsSensorRegionState>? GetRegions(EntityUid gridUid)
    {
        if (_regionCache.TryGetValue(gridUid, out var cached) && cached.Tick == _timing.CurTick)
            return cached.Regions;

        var regions = new List<KsSensorRegionState>();
        AddRegions(regions, gridUid, gridUid);

        // Datalinked allies' coverage, for the sector map's network picture. The apexes
        // go through the SAME console-grid inverse matrix, so relayed cones arrive
        // framed against the console grid like own ones: the ally's grid can be beyond
        // PVS, where the client could never resolve its transform itself. Between
        // pushes a relayed apex therefore rides the console grid, not the ally, which
        // is acceptable at the sensor-tick cadence (the same freeze contacts have).
        if (_datalinks.TryGetCoverageAllies(gridUid, out var allies))
        {
            var mapId = Transform(gridUid).MapID;

            foreach (var ally in allies)
            {
                if (!TerminatingOrDeleted(ally) && Transform(ally).MapID == mapId)
                    AddRegions(regions, ally, gridUid);
            }
        }

        var result = regions.Count > 0 ? regions : null;
        _regionCache[gridUid] = (_timing.CurTick, result);

        var frameComponent = EnsureComp<KsSensorPushFrameComponent>(gridUid);
        var (position, rotation) = _transform.GetWorldPositionRotation(gridUid);
        frameComponent.Yaw = rotation.Theta;
        frameComponent.Position = position;
        frameComponent.BuiltTick = _timing.CurTick;
        frameComponent.MapId = Transform(gridUid).MapID;
        return result;
    }

    /// <summary>
    ///     Adds the grids whose regions no longer fit: they have moved or turned, have left the map, or were last worked out
    ///         <see cref="MaxCoverageAge"/> ago. Each is then forgotten: a still-watched grid is recorded again by the push
    ///         this leads to, and a no-longer-watched one stops forcing traffic after this one shot.
    /// </summary>
    public void TakeStaleGrids(HashSet<EntityUid> gridUids)
    {
        var query = AllEntityQuery<KsSensorPushFrameComponent, TransformComponent>();
        while (query.MoveNext(out var gridUid, out var frameComponent, out var xform))
        {
            if (!IsStale(frameComponent, xform))
                continue;

            gridUids.Add(gridUid);
            RemCompDeferred(gridUid, frameComponent);
        }
    }

    private bool IsStale(KsSensorPushFrameComponent frameComponent, TransformComponent xform)
    {
        if (xform.MapID != frameComponent.MapId ||
            (_timing.CurTick.Value - frameComponent.BuiltTick.Value) * _timing.TickPeriod >= MaxCoverageAge)
            return true;

        var (position, rotation) = _transform.GetWorldPositionRotation(xform);
        var turned = Angle.ShortestDistance(new Angle(frameComponent.Yaw), rotation).Theta;
        return Math.Abs(turned) > YawPushEpsilon ||
               Vector2.DistanceSquared(position, frameComponent.Position) > MovePushDistance * MovePushDistance;
    }

    /// <summary>
    ///     Adds what <paramref name="sourceGrid"/> covers, in the frame of <paramref name="consoleGrid"/>. They differ for a
    ///         datalinked ally.
    /// </summary>
    private void AddRegions(List<KsSensorRegionState> regions, EntityUid sourceGrid, EntityUid consoleGrid)
    {
        var frame = new ConsoleFrame(GetNetEntity(consoleGrid), _transform.GetInvWorldMatrix(consoleGrid), sourceGrid != consoleGrid);
        AddSensorFans(regions, sourceGrid, frame);
        AddJammerSlices(regions, sourceGrid, frame);
    }

    private void AddSensorFans(List<KsSensorRegionState> regions, EntityUid sourceGrid, ConsoleFrame frame)
    {
        var query = EntityQueryEnumerator<KsSensorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var sensor, out var xform))
        {
            if (xform.GridUid != sourceGrid || !sensor.ShowCoverage)
                continue;

            if (!_sensors.IsSensorOperational((uid, sensor, xform)))
                continue;

            var fan = GetSensorFan((uid, sensor));
            if (fan.World is not { Count: > 1 } world)
                continue;

            // Apex grid-local so the fan rides the ship; the boundary as world-oriented
            // offsets from the apex, because the rays are cast at world-fixed angles:
            // a spinning ship must not carry its occlusion notches around with the
            // hull. The client recombines them against its live transforms each frame.
            var points = new List<Vector2>(world.Count) { Vector2.Transform(world[0], frame.InvMatrix) };
            for (var i = 1; i < world.Count; i++)
                points.Add(world[i] - world[0]);

            regions.Add(new KsSensorRegionState
            {
                Grid = frame.Grid,
                Sensor = GetNetEntity(uid),
                Type = sensor.Type,
                Emitting = fan.Emitting,
                Relayed = frame.Relayed,
                WorldOffsets = true,
                Points = points,
            });
        }
    }

    private Fan GetSensorFan(Entity<KsSensorComponent> sensor)
    {
        if (_fanCache.TryGetValue(sensor.Owner, out var cached) && cached.Tick == _timing.CurTick)
            return cached.Fan;

        // An actively-emitting behavior marks its cone on the coverage event
        // (radar: on == emitting), so the "you are lit up" pulse rides the
        // behavior component rather than the classification enum.
        var ev = new KsSensorCoverageEvent(sensor);
        RaiseLocalEvent(sensor.Owner, ref ev);

        var fan = new Fan(ev.WorldPoints, ev.Emitting);
        _fanCache[sensor.Owner] = (_timing.CurTick, fan);
        return fan;
    }

    /// <summary>
    ///     The slices of a grid's operational jammers, so its own console can aim them.
    ///         Unlike a sensor fan this is a plain directional pie slice with no occlusion:
    ///         jamming ignores line of sight, so the drawn cone does too.
    /// </summary>
    private void AddJammerSlices(List<KsSensorRegionState> regions, EntityUid sourceGrid, ConsoleFrame frame)
    {
        // A suppressed jammer emits nothing, so drawing its wedge would show the crew a
        // coverage area they do not have.
        if (_emissions.IsGridJammerSuppressed(sourceGrid))
            return;

        var query = EntityQueryEnumerator<KsJammerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var jammer, out var xform))
        {
            if (xform.GridUid != sourceGrid || !jammer.ShowCoverage)
                continue;

            if (!_emissions.IsJammerOperational((uid, jammer, xform)))
                continue;

            if (GetJammerSlice((uid, jammer), xform).World is not { Count: > 2 } world)
                continue;

            var points = new List<Vector2>(world.Count);
            foreach (var point in world)
                points.Add(Vector2.Transform(point, frame.InvMatrix));

            regions.Add(new KsSensorRegionState
            {
                Grid = frame.Grid,
                Sensor = GetNetEntity(uid),
                Type = KsSensorType.Jammer,
                Emitting = true,
                Relayed = frame.Relayed,
                Points = points,
            });
        }
    }

    private Fan GetJammerSlice(Entity<KsJammerComponent> jammer, TransformComponent xform)
    {
        if (_fanCache.TryGetValue(jammer.Owner, out var cached) && cached.Tick == _timing.CurTick)
            return cached.Fan;

        var fan = new Fan(BuildJammerCone(jammer, xform), Emitting: true);
        _fanCache[jammer.Owner] = (_timing.CurTick, fan);
        return fan;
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

    private readonly record struct Fan(List<Vector2>? World, bool Emitting);

    /// <summary>
    ///     How to file a region for one grid's consoles.
    /// </summary>
    private readonly record struct ConsoleFrame(NetEntity Grid, Matrix3x2 InvMatrix, bool Relayed);
}
