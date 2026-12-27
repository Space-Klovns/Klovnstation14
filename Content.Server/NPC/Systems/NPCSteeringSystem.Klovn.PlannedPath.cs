using Content.Server._KS14.NPC.Pathfinding;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCSteeringSystem
{
    /// <summary>
    ///     How much longer or shorter a new path may be and still count as the same way, in tiles: one asked for often would
    ///         otherwise use up the limit with small differences, a corner cut or not. Less than one step.
    /// </summary>
    private const float KsSameWalkTolerance = 0.75f;

    /// <summary>
    ///     How near the middle of its last tile a planned path is walked, in tiles. <see cref="KsPlannedRangeMargin"/> has
    ///         to be more.
    /// </summary>
    private const float KsPlannedEndTolerance = 0.2f;

    /// <summary>
    ///     How far inside the range it needs a path is planned to end, for it to be in range once it is as near that end as
    ///         it goes.
    /// </summary>
    public const float KsPlannedRangeMargin = 0.25f;

    /// <summary>
    ///     Has it walk <paramref name="path"/>, which was planned to get near enough to where it is going, wherever that
    ///         path ends. Steering only drops it once the target has moved. It used to drop any path that ended further from
    ///         the target than <see cref="NPCSteeringComponent.RepathRange"/>, for one all the way there. There is none
    ///         onto something solid, a turret say: an NPC planned to within range of one gave up a few steps on, raised its
    ///         gun again with the next plan, and so on, twice a second.
    /// </summary>
    /// <param name="maxExtraWalk">If given, how many tiles further than <paramref name="path"/> it may walk in all to get
    ///     there, whatever turns up on the way: a door that will not open, say. Past that it has no path.</param>
    public void KsSetPlannedPath(NPCSteeringComponent steering, List<PathPoly> path, float? maxExtraWalk = null)
    {
        steering.CurrentPath = new Queue<PathPoly>(path);
        steering.KsPlannedGoal = null;
        steering.KsWalkLimit = maxExtraWalk is { } extraWalk && path.Count > 0 ? new KsWalkLimit(path, extraWalk) : null;

        // One that ends as near as steering wants it to is kept as it is.
        if (path.Count == 0 ||
            !_ksPlanetWrap.TryDistance(path[^1].Coordinates, steering.Coordinates, out var distance) ||
            distance <= steering.RepathRange)
            return;

        // On the path's grid, not on the target, which it would move with.
        steering.KsPlannedGoal = _transform.WithEntityId(steering.Coordinates, path[^1].GraphUid);
    }

    /// <summary>
    ///     Whether <paramref name="path"/>, found on the way, keeps the whole walk within the limit of this move, if it has
    ///         one (<see cref="NPCSteeringComponent.KsWalkLimit"/>). If so it becomes the way to hold the next one against,
    ///         with what it adds to the walk taken off the limit: several ways round add up.
    /// </summary>
    private bool KsTryTakeWithinLimit(NPCSteeringComponent steering, MapCoordinates from, List<PathPoly> path, MapCoordinates to)
    {
        if (steering.KsWalkLimit is not { } limit)
            return true;

        // Both measured the same way, for the same path to come out the same.
        var extraWalk = _pathfindingSystem.KsGetPathLengthLeft(from, path, to) -
            _pathfindingSystem.KsGetPathLengthLeft(from, limit.Path, to);

        if (MathF.Abs(extraWalk) < KsSameWalkTolerance)
            extraWalk = 0f;

        if (extraWalk > limit.ExtraWalk)
            return false;

        // A copy, as steering takes the tiles already behind it off the path it walks.
        steering.KsWalkLimit = new KsWalkLimit(new List<PathPoly>(path), limit.ExtraWalk - extraWalk);
        return true;
    }

    /// <summary>
    ///     Whether <paramref name="distance"/> from the middle of the next tile is too far to be done with that tile, as it
    ///         is where a planned path ends. That was found good from the middle: at its edge it may still be out of range.
    /// </summary>
    private static bool KsIsShortOfPlannedEnd(NPCSteeringComponent steering, float distance)
    {
        return steering.KsPlannedGoal != null && steering.CurrentPath.Count == 1 && distance > KsPlannedEndTolerance;
    }
}
