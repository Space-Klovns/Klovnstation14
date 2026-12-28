using System.Numerics;
using Content.Shared._KS14.Sensors;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Server._KS14.Sensors.Behaviors;

/// <summary>
///     How well a sensor picks up a grid by the strength of its signature ("Model B"): one below the floor is never
///         seen; otherwise the range tapers from the sensor's full one as the signature falls below what is
///         needed to be seen there.
/// </summary>
public readonly record struct KsSignatureCurve(float MinDetectable, float MinDetectableAtMaxRange, float Factor)
{
    /// <summary>
    ///     How far off a target of that signature is detected. Zero when it never is.
    /// </summary>
    public float GetRange(float signature, float maxRange)
    {
        return signature < MinDetectable
            ? 0f
            : Math.Clamp(maxRange - Factor * (MinDetectableAtMaxRange - signature), 0f, maxRange);
    }

    /// <summary>
    ///     The signature a target actually needs for this sensor to perceive it at all: the
    ///         declared floor, or the signature at which the range taper bottoms out
    ///         if that bites first. Taking the declared floor alone would let a hull the
    ///         sweep can never detect go on casting a shadow over the targets behind it.
    /// </summary>
    public float GetPerceptionFloor(float maxRange)
    {
        return MathF.Max(MinDetectable, MinDetectableAtMaxRange - maxRange / Factor);
    }
}

/// <summary>
///     Shared shape of the sensors that detect a grid by what it radiates or reflects (IRST, radar), in line of sight and
///         within a range set by a <see cref="KsSignatureCurve"/>. A hull too faint for the sensor to perceive casts no
///         shadow: rays bleed through it. Abstract and never registered on its own, like
///         <see cref="KsLosSensorSystem"/> it extends.
/// </summary>
public abstract partial class KsSignatureSensorSystem : KsLosSensorSystem
{
    [Dependency] private KsSensorIntelSystem _intel = default!;

    /// <summary>
    ///     Scratch, rebuilt per sweep and per cone: grids too faint for this sensor to
    ///         perceive. The sensor's own grid is never added, so it still blocks.
    /// </summary>
    protected readonly HashSet<EntityUid> TransparentGrids = new();

    /// <summary>
    ///     The signature this kind of sensor goes by.
    /// </summary>
    protected abstract float GetSignature(EntityUid gridUid);

    /// <summary>
    ///     Adds a detection for every grid the sensor picks up.
    /// </summary>
    protected void SweepSignatures(ref KsSensorSweepEvent args, TransformComponent sensorXform, KsSignatureCurve curve)
    {
        var sensor = args.Sensor.Comp;
        var sensorPos = XformSystem.GetWorldPosition(sensorXform);
        var ownGrid = sensorXform.GridUid ?? default;

        // A target's per-signature effective range only ever shrinks inside this broadphase box.
        GatherGrids(sensorXform.MapID, sensorPos, sensor.MaxRange, ownGrid, curve.GetPerceptionFloor(sensor.MaxRange));

        foreach (var grid in Grids)
        {
            if (grid.Owner == ownGrid || !IsTrackable(grid, sensor, out var physics))
                continue;

            var range = curve.GetRange(GetSignature(grid.Owner), sensor.MaxRange);
            if (range <= 0f)
                continue;

            var (worldPos, worldRot) = XformSystem.GetWorldPositionRotation(grid.Owner);

            if (!IsAnyPartVisible(sensorXform.MapID, sensorPos, range, grid.Owner, grid.Comp.LocalAABB, worldPos, worldRot, ownGrid, TransparentGrids))
                continue;

            // The name is carried so a sensor with providesName can reveal it; for one
            // that does not (the default) filing the detection drops it.
            args.Detections.Add(new KsSensorDetection(
                grid.Owner,
                worldPos + worldRot.RotateVec(physics.LocalCenter),
                worldRot,
                physics.LinearVelocity,
                physics.BodyType == BodyType.Static,
                grid.Comp.LocalAABB,
                physics.LocalCenter,
                MetaData(grid.Owner).EntityName,
                _intel.Evaluate(sensor.Intel, grid.Owner, physics, grid.Comp)));
        }
    }

    /// <summary>
    ///     The coverage fan, bleeding through the same faint hulls the sweep does, or the cone would stop at one
    ///         while the sweep still detects the target beyond it.
    /// </summary>
    protected List<Vector2>? ComputeSignatureCoverage(Entity<KsSensorComponent> sensor, KsSignatureCurve curve, float reach)
    {
        var sensorXform = Transform(sensor);
        if (sensorXform.MapID == MapId.Nullspace)
            return null;

        var ownGrid = sensorXform.GridUid ?? default;
        GatherGrids(sensorXform.MapID, XformSystem.GetWorldPosition(sensorXform), reach, ownGrid, curve.GetPerceptionFloor(sensor.Comp.MaxRange));

        return ComputeCoverage(sensor, ownGrid, TransparentGrids, reach: reach);
    }

    /// <summary>
    ///     Gathers the grids within <paramref name="range"/>, and which of them are too faint to perceive.
    /// </summary>
    private void GatherGrids(MapId mapId, Vector2 sensorPos, float range, EntityUid ownGrid, float perceptionFloor)
    {
        GatherGrids(mapId, sensorPos, range);

        TransparentGrids.Clear();
        foreach (var grid in Grids)
        {
            if (grid.Owner != ownGrid && GetSignature(grid.Owner) < perceptionFloor)
                TransparentGrids.Add(grid.Owner);
        }
    }
}
