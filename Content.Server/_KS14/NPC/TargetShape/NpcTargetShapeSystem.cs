using System.Numerics;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Physics;

namespace Content.Server._KS14.NPC.TargetShape;

/// <summary>
///     A target too big to be one point to an NPC: a vehicle, whose hull reaches tiles past its middle. Sight, line of fire
///         and range to one go by its body, not its transform, which a wall corner or a window frame can hide while most
///         of the hull is in plain view. Everything else is one point, as before, and pays only for a component check.
/// </summary>
/// <remarks>
///     The body is the box round the vehicle's hard fixtures, in its own frame, turned with it. Its sample points are its
///         middle first, then the middle of each side, then its corners, each a little inside the body, so that a ray to
///         one that is clear reaches the hull and not the floor beside it. Callers try them in that order and stop at the
///         first that is clear.
/// </remarks>
public sealed partial class NpcTargetShapeSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<VehicleComponent> _vehicleQuery = default!;

    /// <summary>
    ///     How many sample points <see cref="GetSamplePoints"/> can write: the middle, four sides and four corners.
    /// </summary>
    public const int MaxSamplePoints = 9;

    /// <summary>
    ///     How far inside the body's edge the sample points are, in tiles.
    /// </summary>
    private const float SampleInset = 0.2f;

    /// <summary>
    ///     The box round <paramref name="uid"/>'s hard fixtures in its own frame, if it is a target with a body to speak of.
    /// </summary>
    public bool TryGetLocalBounds(EntityUid uid, out Box2 bounds)
    {
        bounds = default;
        if (!_vehicleQuery.HasComp(uid) || !_fixturesQuery.TryComp(uid, out var fixturesComponent))
            return false;

        var found = false;
        foreach (var fixture in fixturesComponent.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            var fixtureBounds = fixture.Shape.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0);
            bounds = found ? bounds.Union(fixtureBounds) : fixtureBounds;
            found = true;
        }

        return found;
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is more than one point to an NPC.
    /// </summary>
    public bool HasShape(EntityUid uid)
    {
        return TryGetLocalBounds(uid, out _);
    }

    /// <summary>
    ///     Writes the world positions an NPC may see or shoot <paramref name="uid"/> at into <paramref name="points"/>, which
    ///         holds at least <see cref="MaxSamplePoints"/>, and says how many: its middle first, and for a target with a body
    ///         (<see cref="TryGetLocalBounds"/>) the middles of its sides and its corners after.
    /// </summary>
    public int GetSamplePoints(EntityUid uid, Vector2[] points)
    {
        var (position, rotation) = _transformSystem.GetWorldPositionRotation(uid);
        points[0] = position;
        if (!TryGetLocalBounds(uid, out var bounds))
            return 1;

        var insetX = MathF.Min(SampleInset, bounds.Width / 2f);
        var insetY = MathF.Min(SampleInset, bounds.Height / 2f);
        var left = bounds.Left + insetX;
        var right = bounds.Right - insetX;
        var bottom = bounds.Bottom + insetY;
        var top = bounds.Top - insetY;
        var middle = bounds.Center;

        var count = 1;
        points[count++] = position + rotation.RotateVec(new Vector2(left, middle.Y));
        points[count++] = position + rotation.RotateVec(new Vector2(right, middle.Y));
        points[count++] = position + rotation.RotateVec(new Vector2(middle.X, bottom));
        points[count++] = position + rotation.RotateVec(new Vector2(middle.X, top));
        points[count++] = position + rotation.RotateVec(new Vector2(left, bottom));
        points[count++] = position + rotation.RotateVec(new Vector2(right, bottom));
        points[count++] = position + rotation.RotateVec(new Vector2(left, top));
        points[count++] = position + rotation.RotateVec(new Vector2(right, top));
        return count;
    }

    /// <summary>
    ///     The point of <paramref name="uid"/>'s body nearest <paramref name="worldPosition"/>, in world space: the edge of a
    ///         vehicle's hull, or <paramref name="worldPosition"/> itself inside it; for anything else, its position.
    /// </summary>
    public Vector2 GetNearestPoint(EntityUid uid, Vector2 worldPosition)
    {
        var (position, rotation) = _transformSystem.GetWorldPositionRotation(uid);
        if (!TryGetLocalBounds(uid, out var bounds))
            return position;

        var local = (-rotation).RotateVec(worldPosition - position);
        var nearest = new Vector2(Math.Clamp(local.X, bounds.Left, bounds.Right), Math.Clamp(local.Y, bounds.Bottom, bounds.Top));
        return position + rotation.RotateVec(nearest);
    }

    /// <summary>
    ///     How far <paramref name="worldPosition"/> is from <paramref name="uid"/>: from its body's nearest point
    ///         (<see cref="GetNearestPoint"/>).
    /// </summary>
    public float GetDistance(EntityUid uid, Vector2 worldPosition)
    {
        return (GetNearestPoint(uid, worldPosition) - worldPosition).Length();
    }
}
