using System.Numerics;
using Content.Shared._KS14.Sensors;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Shared.Map;

namespace Content.Server._KS14.Sensors.Behaviors;

/// <summary>
///     Answers sensor sweeps and coverage requests for <see cref="KsIrstComponent"/>.
///         Infrared search and track detects a grid by its thermal signature (the
///         summed heat of its exterior walls,
///         <see cref="KsSensorIntelSystem.GetThermalSignature"/>) rather than by
///         clean sight, so a hot ship is picked up far past visual range while a
///         cold one hides. Detection is still line-of-sight gated exactly like
///         visual search (own hull and other grids block it, reusing
///         <see cref="KsLosSensorSystem"/>), but the range a target can be seen at
///         scales with its signature (Model B, see <see cref="KsIrstComponent"/>).
///     A stock IRST contact resolves no name: anonymity is the
///         <see cref="KsSensorComponent.ProvidesName"/> data default rather than a
///         hard rule here, so an identifying IRST is a pure-YAML opt-in. Unlike
///         visual search, this system does NOT answer
///         <see cref="KsSensorPointVisibleEvent"/>: it cannot prove a memory ghost's
///         spot is empty, because a cold ship sitting there is invisible to it. IRST
///         ghosts persist as last-known intel until a sighting revives them, a visual
///         sensor confirms the spot empty, or the target grid is deleted.
/// </summary>
public sealed partial class KsIrstSystem : KsSignatureSensorSystem
{
    [Dependency] private KsSensorIntelSystem _intel = default!;

    /// <summary>Sweep scratch: detected grids, with what frames their life signs grid-locally.</summary>
    private readonly Dictionary<EntityUid, (Matrix3x2 InvMatrix, Vector2 LocalCenter)> _lifeSignFrames = new();

    protected override float GetSignature(EntityUid gridUid)
    {
        return _intel.GetThermalSignature(gridUid);
    }

    private static KsSignatureCurve GetCurve(KsIrstComponent component)
    {
        return new KsSignatureCurve(component.MinDetectable, component.MinDetectableAtMaxRange, component.Factor);
    }

    /// <summary>
    ///     Thermal: it reports what it detects regardless of IFF.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSweep(Entity<KsIrstComponent> ent, ref KsSensorSweepEvent args)
    {
        var sensorXform = Transform(args.Sensor);
        if (sensorXform.MapID == MapId.Nullspace)
            return;

        SweepSignatures(ref args, sensorXform, GetCurve(ent.Comp));

        _lifeSignFrames.Clear();
        foreach (var detection in args.Detections)
            _lifeSignFrames[detection.TargetGrid] = (XformSystem.GetInvWorldMatrix(detection.TargetGrid), detection.LocalCenter);

        CollectLifeSigns(sensorXform.MapID, XformSystem.GetWorldPosition(sensorXform), args.Sensor.Comp.MaxRange, sensorXform.GridUid ?? default, ref args);
    }

    /// <summary>
    ///     Cosmetic: the coverage fan only feeds radar rendering, never detection.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCoverage(Entity<KsIrstComponent> ent, ref KsSensorCoverageEvent args)
    {
        args.WorldPoints = ComputeSignatureCoverage(args.Sensor, GetCurve(ent.Comp), args.Sensor.Comp.MaxRange);
    }

    /// <summary>
    ///     Aboard a detected grid the hull track is the resolution: no per-creature
    ///         ray, offsets grid-local so dots ride the dead-reckoned contact. A
    ///         free-floater is a point source: full range, no taper, same occluder LOS
    ///         as a grid. Cold hulls and junk grids conceal their riders.
    /// </summary>
    private void CollectLifeSigns(MapId mapId, Vector2 sensorPos, float maxRange, EntityUid ownGrid, ref KsSensorSweepEvent args)
    {
        var rangeSq = maxRange * maxRange;

        var query = AllEntityQuery<MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var mob, out var xform))
        {
            if (mob.CurrentState == MobState.Dead || xform.MapID != mapId)
                continue;

            if (xform.GridUid is { } mobGrid)
            {
                if (!_lifeSignFrames.TryGetValue(mobGrid, out var frame))
                    continue;

                var offset = Vector2.Transform(XformSystem.GetWorldPosition(xform), frame.InvMatrix) - frame.LocalCenter;
                args.LifeSigns ??= new();
                if (!args.LifeSigns.TryGetValue(mobGrid, out var offsets))
                    args.LifeSigns[mobGrid] = offsets = new();
                offsets.Add(offset);
                continue;
            }

            var worldPos = XformSystem.GetWorldPosition(xform);
            if ((worldPos - sensorPos).LengthSquared() > rangeSq)
                continue;

            // No target grid to ignore: a floater occludes nothing, not even itself.
            if (!HasLos(mapId, sensorPos, worldPos, default, ownGrid, TransparentGrids))
                continue;

            args.LifeSignFloaters ??= new();
            args.LifeSignFloaters.TryAdd(uid, worldPos);
        }
    }
}
