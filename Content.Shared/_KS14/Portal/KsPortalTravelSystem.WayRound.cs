using System.Numerics;

namespace Content.Shared._KS14.Portal;

public sealed partial class KsPortalTravelSystem
{
    /// <summary>
    ///     How far past the end of a doorway to go round it.
    /// </summary>
    private const float WayRoundClearance = 0.4f;

    /// <summary>
    ///     How far to either side of a doorway to keep while going round it.
    /// </summary>
    private const float WayRoundDistance = 0.3f;

    [Dependency] private EntityQuery<KsPortalTravellerComponent> _travellerQuery = default!;

    /// <summary>
    ///     Where <paramref name="uid"/> should head instead of straight for <paramref name="goal"/>, if that would take it
    ///         through the doorway of a portal it is near, and so somewhere else: past the doorway's nearer end.
    /// </summary>
    /// <param name="goal">In world space, on its own map.</param>
    /// <param name="ignoredPortalUid">A portal it means to go through.</param>
    public bool TryGetWayRound(EntityUid uid, Vector2 goal, EntityUid? ignoredPortalUid, out Vector2 wayRound)
    {
        wayRound = default;
        if (!_travellerQuery.TryComp(uid, out var travellerComponent))
            return false;

        var position = _transformSystem.GetWorldPosition(uid);

        foreach (var (portalUid, lastSide) in travellerComponent.Sides)
        {
            if (portalUid == ignoredPortalUid ||
                !CarriesTravellers(portalUid) ||
                !_viewQuery.TryComp(portalUid, out var viewComponent))
                continue;

            var (portalPosition, doorwayRotation) = _transformSystem.GetWorldPositionRotation(portalUid);
            if (viewComponent.FacesViewer && !travellerComponent.DoorwayRotations.TryGetValue(portalUid, out doorwayRotation))
                continue;

            var local = KsPortalTransform.ToPortalFrame(position, portalPosition, doorwayRotation);
            var localGoal = KsPortalTransform.ToPortalFrame(goal, portalPosition, doorwayRotation);
            if (!TryGetLocalWayRound(local, localGoal, lastSide, viewComponent.Width * 0.5f, out var localWayRound))
                continue;

            wayRound = portalPosition + doorwayRotation.RotateVec(localWayRound);
            return true;
        }

        return false;
    }

    /// <summary>
    ///     <see cref="TryGetWayRound"/> in a portal's own frame, with its doorway from -<paramref name="halfWidth"/> to
    ///         <paramref name="halfWidth"/> on the X axis.
    /// </summary>
    private static bool TryGetLocalWayRound(Vector2 position, Vector2 goal, int lastSide, float halfWidth, out Vector2 wayRound)
    {
        wayRound = default;

        // On the line itself, it is still on the side it came from.
        var side = position.Y == 0f ? lastSide : Math.Sign(position.Y);
        if (side == 0 || goal.Y * side >= 0f)
            return false;

        var crossingX = position.X + (goal.X - position.X) * position.Y / (position.Y - goal.Y);
        if (MathF.Abs(crossingX) > halfWidth + WayRoundClearance * 0.5f)
            return false;

        // The end it is nearer, so that it does not change its mind halfway. From the middle, the one the goal is towards.
        var end = MathF.Abs(position.X) > 0.05f ? MathF.Sign(position.X) : goal.X < 0f ? -1 : 1;

        // Along the doorway until past its end, and only then across the line.
        var pastEnd = position.X * end > halfWidth + WayRoundClearance * 0.5f;
        wayRound = new Vector2(end * (halfWidth + WayRoundClearance), pastEnd ? -side * WayRoundDistance : side * WayRoundDistance);
        return true;
    }
}
