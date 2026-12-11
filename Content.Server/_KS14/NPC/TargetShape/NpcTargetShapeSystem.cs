using System.Numerics;
using Content.Server.NPC.Pathfinding;
using Content.Shared.NPC;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Map;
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
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;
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

    /// <summary>
    ///     How far outside a vehicle's hull a spot to stand at beside it is (<see cref="TryGetApproachOffset"/>), in tiles, at
    ///         the least: a mob's half-width and a little room.
    /// </summary>
    public const float ApproachClearance = 0.5f;

    /// <summary>
    ///     How much further out a spot is tried each time one is not free, and how many times. The navmesh walls off a whole
    ///         tile that a hull leaves too narrow for a mob, so the free floor beside a hull can start most of a tile out.
    /// </summary>
    private const float ApproachClearanceStep = 0.25f;

    private const int ApproachClearanceSteps = 3;

    /// <summary>
    ///     Most ways out from a hull <see cref="TryGetApproachOffset"/> weighs: straight out from its nearest part, from the
    ///         middles of its four sides and from its four corners.
    /// </summary>
    private const int MaxApproachDirections = 9;

    /// <summary>
    ///     Each way out: the point on the hull's edge, and the way out from it, one tile long on each axis it goes along.
    /// </summary>
    private readonly (Vector2 Edge, Vector2 Out)[] _approachDirections = new (Vector2, Vector2)[MaxApproachDirections];

    /// <summary>
    ///     A spot to stand at beside <paramref name="uid"/>'s body, nearest <paramref name="worldPosition"/> and free to
    ///         walk to by the navmesh, as an offset in the vehicle's own frame, so that it goes where the hull goes and turns
    ///         as it turns. Each way out from the hull (straight out from the part nearest <paramref name="worldPosition"/>,
    ///         the middle of each side, each corner) gives the nearest spot out that way that is free, from
    ///         <see cref="ApproachClearance"/> out; the nearest of those wins. False for a target that is one point
    ///         (<see cref="HasShape"/>), whose spot is itself, or when none is free.
    /// </summary>
    /// <remarks>
    ///     A melee NPC can't go to a hull's middle: every tile under the hull is a wall on the navmesh, so a path there
    ///         never ends, and it would never get to within arm's reach of the middle anyway.
    /// </remarks>
    public bool TryGetApproachOffset(EntityUid uid, Vector2 worldPosition, out Vector2 localOffset)
    {
        localOffset = default;
        if (!TryGetLocalBounds(uid, out var bounds))
            return false;

        var (position, rotation) = _transformSystem.GetWorldPositionRotation(uid);
        var local = (-rotation).RotateVec(worldPosition - position);
        var middle = bounds.Center;

        var count = 0;
        _approachDirections[count++] = GetNearestWayOut(bounds, local);
        _approachDirections[count++] = (new Vector2(bounds.Left, middle.Y), new Vector2(-1f, 0f));
        _approachDirections[count++] = (new Vector2(bounds.Right, middle.Y), new Vector2(1f, 0f));
        _approachDirections[count++] = (new Vector2(middle.X, bounds.Bottom), new Vector2(0f, -1f));
        _approachDirections[count++] = (new Vector2(middle.X, bounds.Top), new Vector2(0f, 1f));
        _approachDirections[count++] = (new Vector2(bounds.Left, bounds.Bottom), new Vector2(-1f, -1f));
        _approachDirections[count++] = (new Vector2(bounds.Right, bounds.Bottom), new Vector2(1f, -1f));
        _approachDirections[count++] = (new Vector2(bounds.Left, bounds.Top), new Vector2(-1f, 1f));
        _approachDirections[count++] = (new Vector2(bounds.Right, bounds.Top), new Vector2(1f, 1f));

        var found = false;
        var bestDistanceSquared = float.MaxValue;
        for (var i = 0; i < count; i++)
        {
            var (edge, wayOut) = _approachDirections[i];
            for (var step = 0; step <= ApproachClearanceSteps; step++)
            {
                var spot = edge + wayOut * (ApproachClearance + step * ApproachClearanceStep);
                if (!IsFreeToStand(uid, spot))
                    continue;

                // Only the nearest free spot this way out counts: one further out never stands in for it, however much
                //      nearer the NPC it is
                var distanceSquared = (spot - local).LengthSquared();
                if (distanceSquared < bestDistanceSquared)
                {
                    localOffset = spot;
                    bestDistanceSquared = distanceSquared;
                    found = true;
                }

                break;
            }
        }

        return found;
    }

    /// <summary>
    ///     Whether the spot <paramref name="localOffset"/> beside <paramref name="uid"/> (<see cref="TryGetApproachOffset"/>)
    ///         is still free to stand at: the hull has moved or turned since, and something else may stand there now.
    /// </summary>
    public bool IsApproachOffsetFree(EntityUid uid, Vector2 localOffset)
    {
        return IsFreeToStand(uid, localOffset);
    }

    /// <summary>
    ///     The part of <paramref name="bounds"/> nearest <paramref name="local"/>, in the same frame, and the way straight out
    ///         from it: out through whichever side is nearer for a point inside.
    /// </summary>
    private static (Vector2 Edge, Vector2 Out) GetNearestWayOut(Box2 bounds, Vector2 local)
    {
        var nearest = new Vector2(Math.Clamp(local.X, bounds.Left, bounds.Right), Math.Clamp(local.Y, bounds.Bottom, bounds.Top));
        var outward = local - nearest;
        if (outward.LengthSquared() > 0.0001f)
            return (nearest, Vector2.Normalize(outward));

        var toLeft = local.X - bounds.Left;
        var toRight = bounds.Right - local.X;
        var toBottom = local.Y - bounds.Bottom;
        var toTop = bounds.Top - local.Y;
        var least = MathF.Min(MathF.Min(toLeft, toRight), MathF.Min(toBottom, toTop));
        if (least == toLeft)
            return (new Vector2(bounds.Left, local.Y), new Vector2(-1f, 0f));
        if (least == toRight)
            return (new Vector2(bounds.Right, local.Y), new Vector2(1f, 0f));
        if (least == toBottom)
            return (new Vector2(local.X, bounds.Bottom), new Vector2(0f, -1f));
        return (new Vector2(local.X, bounds.Top), new Vector2(0f, 1f));
    }

    /// <summary>
    ///     Whether the navmesh has floor that nothing solid covers at <paramref name="localOffset"/> in
    ///         <paramref name="uid"/>'s frame, on the grid it is on.
    /// </summary>
    private bool IsFreeToStand(EntityUid uid, Vector2 localOffset)
    {
        if (_pathfindingSystem.GetPoly(new EntityCoordinates(uid, localOffset)) is not { } poly || !poly.IsValid())
            return false;

        return (poly.Data.Flags & PathfindingBreadcrumbFlag.Space) == 0 &&
            poly.Data.CollisionLayer == 0 &&
            poly.Data.CollisionMask == 0;
    }
}
