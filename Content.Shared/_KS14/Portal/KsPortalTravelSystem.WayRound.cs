using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Shared._KS14.Portal;

public sealed partial class KsPortalTravelSystem
{
    /// <summary>
    ///     How far past the end of a doorway to go round it.
    /// </summary>
    private const float WayRoundClearance = 0.4f;

    /// <summary>
    ///     How much room there must be beyond that, for the one going round.
    /// </summary>
    private const float WayRoundBodyRadius = 0.35f;

    /// <summary>
    ///     How far to either side of a doorway to keep while going round it.
    /// </summary>
    private const float WayRoundDistance = 0.3f;

    /// <summary>
    ///     A goal nearer a doorway's line than this is on it. A path's points are the middles of tiles, as doorways are.
    /// </summary>
    private const float OnLineDistance = 0.15f;

    /// <summary>
    ///     How far ahead to aim on the way along a doorway. An NPC steers in coarse steps, so aiming for the far end of a
    ///         long one would let it drift into the doorway before it was far enough off to turn.
    /// </summary>
    private const float WayRoundLookAhead = 0.5f;

    /// <summary>
    ///     How far ahead of itself something is taken to slide, in seconds, before it can turn away from a doorway.
    /// </summary>
    private const float WayRoundSlideTime = 0.25f;

    [Dependency] private EntityQuery<KsPortalTravellerComponent> _travellerQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    /// <summary>
    ///     Where <paramref name="uid"/> should head instead of straight for <paramref name="goal"/>, if that would take it
    ///         through the doorway of a portal it is near, and so to another map: past the doorway's nearer end, or the
    ///         other one if something is in the way there. If neither end will do, it is kept on its side.
    /// </summary>
    /// <remarks>
    ///     Doorways that lead somewhere on the same map are left alone: they may be the only way there, or a planet's seam,
    ///         which has no way round.
    /// </remarks>
    /// <param name="goal">In world space, on its own map.</param>
    /// <param name="ignoredPortalUid">A portal it means to go through.</param>
    /// <param name="isGoalOnLine">
    ///     Whether the goal is on the doorway's own line, neither side of it. The way round then only goes along to it:
    ///         which end to go round, if any, depends on where it goes from there.
    /// </param>
    public bool TryGetWayRound(EntityUid uid, Vector2 goal, EntityUid? ignoredPortalUid, out Vector2 wayRound, out bool isGoalOnLine)
    {
        wayRound = default;
        isGoalOnLine = false;
        if (!_travellerQuery.TryComp(uid, out var travellerComponent) || travellerComponent.Sides.Count == 0)
            return false;

        var travellerTransform = _transformQuery.Comp(uid);
        var traveller = new Entity<KsPortalTravellerComponent, TransformComponent>(uid, travellerComponent, travellerTransform);
        var position = _transformSystem.GetWorldPosition(travellerTransform);

        if (!TryGetFirstDoorway(traveller, position, goal, ignoredPortalUid, out var doorway))
            return false;

        doorway = JoinNeighbours(traveller, doorway, ignoredPortalUid);

        var (_, collisionMask) = _physicsSystem.GetHardCollision(uid);
        var localVelocity = _physicsQuery.TryComp(uid, out var physicsComponent)
            ? (-doorway.Rotation).RotateVec(GetVelocityRelativeTo(doorway.PortalUid, (uid, travellerTransform, physicsComponent)))
            : Vector2.Zero;
        var local = doorway.ToLocal(position);

        // On the line itself, it is still on the side it came from.
        var side = local.Y == 0f ? doorway.LastSide : Math.Sign(local.Y);

        // Not through, but right to the line: walking on to it would overshoot, so it stops short.
        var localGoal = doorway.ToLocal(goal);
        if (MathF.Abs(localGoal.Y) < OnLineDistance)
        {
            isGoalOnLine = true;
            wayRound = GetPointAlong(localGoal.X);
            return true;
        }

        // The end it is nearer, so that it does not change its mind halfway. From the middle, the one the goal is towards.
        var fromMiddle = local.X - doorway.Middle;
        if (MathF.Abs(fromMiddle) <= 0.05f)
            fromMiddle = localGoal.X - doorway.Middle;

        var end = fromMiddle < 0f ? -1 : 1;
        var clear = IsEndClear(end);

        if (!clear && IsEndClear(-end))
        {
            end = -end;
            clear = true;
        }

        // Along the doorway until past its end, and only then across the line.
        wayRound = clear && doorway.IsPastEnd(local.X, end)
            ? doorway.GetPointPastEnd(end, WayRoundClearance, -side)
            : GetPointAlong(doorway.GetXPastEnd(end, WayRoundClearance));
        return true;

        Vector2 GetPointAlong(float towardsX)
        {
            // Sliding into the doorway, it gets clear of it first.
            if ((local.Y + localVelocity.Y * WayRoundSlideTime) * side < WayRoundDistance * 0.5f)
                return doorway.ToWorld(local.X, local.Y + side);

            var nextX = local.X + Math.Clamp(towardsX - local.X, -WayRoundLookAhead, WayRoundLookAhead);
            return doorway.ToWorld(nextX, side * WayRoundDistance);
        }

        bool IsEndClear(int checkedEnd)
        {
            var outer = WayRoundClearance + WayRoundBodyRadius;
            var near = doorway.GetPointPastEnd(checkedEnd, outer, side);

            return (doorway.IsPastEnd(local.X, checkedEnd) || IsLegClear(position, near)) &&
                   IsLegClear(near, doorway.GetPointPastEnd(checkedEnd, outer, -side)) &&
                   IsLegClear(doorway.GetPointPastEnd(checkedEnd, WayRoundClearance, side), doorway.GetPointPastEnd(checkedEnd, WayRoundClearance, -side));
        }

        bool IsLegClear(Vector2 from, Vector2 to)
        {
            // The way round one doorway may be through another, at an angle to it.
            return !TryGetFirstDoorway(traveller, from, to, ignoredPortalUid, out _) &&
                   !IsBlocked(travellerTransform.MapID, from, to, collisionMask);
        }
    }

    /// <summary>
    ///     The first doorway to another map on the way between two points, of those <paramref name="traveller"/> is near.
    /// </summary>
    private bool TryGetFirstDoorway(
        Entity<KsPortalTravellerComponent, TransformComponent> traveller,
        Vector2 from,
        Vector2 to,
        EntityUid? ignoredPortalUid,
        out Doorway doorway)
    {
        doorway = default;
        var nearest = float.MaxValue;

        foreach (var (portalUid, lastSide) in traveller.Comp1.Sides)
        {
            if (portalUid == ignoredPortalUid ||
                !TryGetDoorway(traveller, portalUid, lastSide, out var candidate) ||
                !candidate.IsBetween(from, to, out var fraction) ||
                fraction >= nearest ||
                !LeadsToOtherMap(portalUid, traveller.Comp2.MapUid))
                continue;

            nearest = fraction;
            doorway = candidate;
        }

        return nearest < float.MaxValue;
    }

    /// <summary>
    ///     <paramref name="doorway"/>, made as long as the whole row if others stand in line with it, with no room between
    ///         them to go through.
    /// </summary>
    private Doorway JoinNeighbours(Entity<KsPortalTravellerComponent, TransformComponent> traveller, Doorway doorway, EntityUid? ignoredPortalUid)
    {
        bool joined;
        do
        {
            joined = false;

            foreach (var (portalUid, lastSide) in traveller.Comp1.Sides)
            {
                if (portalUid == ignoredPortalUid ||
                    !TryGetDoorway(traveller, portalUid, lastSide, out var other) ||
                    !doorway.TryJoin(other, out var longer) ||
                    !LeadsToOtherMap(portalUid, traveller.Comp2.MapUid))
                    continue;

                doorway = longer;
                joined = true;
            }
        } while (joined);

        return doorway;
    }

    private bool TryGetDoorway(
        Entity<KsPortalTravellerComponent, TransformComponent> traveller,
        EntityUid portalUid,
        int lastSide,
        out Doorway doorway)
    {
        doorway = default;
        if (!_viewQuery.TryComp(portalUid, out var viewComponent))
            return false;

        var (portalPosition, rotation) = _transformSystem.GetWorldPositionRotation(portalUid);
        if (viewComponent.FacesViewer && !traveller.Comp1.DoorwayRotations.TryGetValue(portalUid, out rotation))
            return false;

        var halfWidth = viewComponent.Width * 0.5f;
        doorway = new Doorway(portalUid, portalPosition, rotation, -halfWidth, halfWidth, lastSide);
        return true;
    }

    private bool LeadsToOtherMap(EntityUid portalUid, EntityUid? mapUid)
    {
        return CarriesTravellers(portalUid) &&
               _linkedEntitySystem.GetLink(portalUid, out var destinationUid) &&
               _transformQuery.TryComp(destinationUid, out var destinationTransform) &&
               destinationTransform.MapUid != mapUid;
    }

    /// <summary>
    ///     Whether something other than a mob, which may move on, is between two points: a wall, a closet.
    /// </summary>
    private bool IsBlocked(MapId mapId, Vector2 from, Vector2 to, int collisionMask)
    {
        var offset = to - from;
        var length = offset.Length();
        if (length <= 0.01f)
            return false;

        var ray = new CollisionRay(from, offset / length, collisionMask);
        foreach (var _ in _physicsSystem.IntersectRayWithPredicate(mapId, ray, _physicsQuery,
                     static (hitUid, physicsQuery) => !physicsQuery.TryComp(hitUid, out var hitPhysicsComponent) || hitPhysicsComponent.BodyType == BodyType.KinematicController,
                     maxLength: length))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    ///     A doorway in world space. In its own frame it is on the X axis, from <see cref="Left"/> to <see cref="Right"/>.
    /// </summary>
    /// <param name="LastSide">The side of it the traveller was last on.</param>
    private readonly record struct Doorway(EntityUid PortalUid, Vector2 Position, Angle Rotation, float Left, float Right, int LastSide)
    {
        public float Middle => (Left + Right) * 0.5f;

        public Vector2 ToLocal(Vector2 point) => KsPortalTransform.ToPortalFrame(point, Position, Rotation);

        public bool IsPastEnd(float localX, int end)
        {
            return end > 0
                ? localX > Right + WayRoundClearance * 0.5f
                : localX < Left - WayRoundClearance * 0.5f;
        }

        public float GetXPastEnd(int end, float distance) => end > 0 ? Right + distance : Left - distance;

        public Vector2 GetPointPastEnd(int end, float distance, int side) => ToWorld(GetXPastEnd(end, distance), side * WayRoundDistance);

        public Vector2 ToWorld(float localX, float localY) => Position + Rotation.RotateVec(new Vector2(localX, localY));

        /// <summary>
        ///     Whether going between two points crosses it, stops on its line, or passes too close to its end, and how far along.
        /// </summary>
        public bool IsBetween(Vector2 from, Vector2 to, out float fraction)
        {
            fraction = 0f;
            var localFrom = ToLocal(from);
            var localTo = ToLocal(to);

            var side = localFrom.Y == 0f ? LastSide : Math.Sign(localFrom.Y);
            if (side == 0 || localTo.Y * side >= OnLineDistance)
                return false;

            // One that stops short of the line gets as near it as it does at its end.
            fraction = localTo.Y * side >= 0f ? 1f : localFrom.Y / (localFrom.Y - localTo.Y);
            var crossingX = localFrom.X + (localTo.X - localFrom.X) * fraction;
            return !IsPastEnd(crossingX, 1) && !IsPastEnd(crossingX, -1);
        }

        /// <summary>
        ///     This with <paramref name="other"/> added to its length, if that is in line with it, close by, and adds any.
        /// </summary>
        public bool TryJoin(Doorway other, out Doorway longer)
        {
            longer = this;
            var start = ToLocal(other.Position + other.Rotation.RotateVec(new Vector2(other.Left, 0f)));
            var stop = ToLocal(other.Position + other.Rotation.RotateVec(new Vector2(other.Right, 0f)));
            var left = MathF.Min(start.X, stop.X);
            var right = MathF.Max(start.X, stop.X);

            if (MathF.Max(MathF.Abs(start.Y), MathF.Abs(stop.Y)) > WayRoundDistance * 0.5f ||
                left > Right + WayRoundClearance * 2f ||
                right < Left - WayRoundClearance * 2f ||
                left >= Left - 0.01f && right <= Right + 0.01f)
                return false;

            longer = this with { Left = MathF.Min(left, Left), Right = MathF.Max(right, Right) };
            return true;
        }
    }
}
