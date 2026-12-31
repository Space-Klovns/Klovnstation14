using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Pathfinding;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Interaction;
using Content.Shared.NPC;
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
    ///     How near a path gets to something solid, a turret say, which it can go up to and not into.
    /// </summary>
    public const float KsNextToRange = 1.5f;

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
    ///     Whether <paramref name="distance"/> from the middle of <paramref name="node"/>, the next tile, is too far to be
    ///         done with that tile, as it may be where a path ends. That was found good from the middle: at its edge the
    ///         target may still be out of range.
    /// </summary>
    /// <param name="targetDistance">How far it is from where it is going, which it is not in range of yet.</param>
    private bool KsIsShortOfPathEnd(EntityUid uid, NPCSteeringComponent steering, PathPoly node, float distance, float targetDistance)
    {
        if (steering.CurrentPath.Count != 1)
            return false;

        // The same for one that waits for a line to its target: it may only be there from the middle.
        if (steering.KsPlannedGoal != null || steering.ArriveOnLineOfSight)
            return distance > KsPlannedEndTolerance;

        // Too far to walk straight at the target, or with something in the way, it would ask for a path once done with this
        //      one, and be given the same tile again: for good, stood in the corner of it. From the middle it is in range.
        //      If it can't get there, the stuck check gives the move up.
        return targetDistance > steering.Range &&
            _ksPlanetWrap.TryDistance(node.Coordinates, steering.Coordinates, out var endDistance) &&
            endDistance <= steering.Range &&
            (targetDistance >= steering.RepathRange || !KsIsBeelineClear(uid, steering, targetDistance));
    }

    /// <summary>
    ///     Whether it has the line it is moving for (<see cref="NPCSteeringComponent.ArriveOnLineOfSight"/>), of fire or of sight.
    ///         What it is going to is not in the way of itself, solid as a turret may be.
    /// </summary>
    private bool KsHasLineToGoal(EntityUid uid, NPCSteeringComponent steering, float range)
    {
        if (steering.KsArriveOnLineOfFire)
            return _npcLineOfFireSystem.HasLineOfFire(uid, steering.Coordinates, range);

        _ksBeelineGoalUid = steering.Coordinates.EntityId;
        return _interaction.InRangeUnobstructed(uid, steering.Coordinates, range, predicate: _ksIsGoal);
    }

    /// <summary>
    ///     Whether something is <see cref="_ksBeelineGoalUid"/>, for <see cref="KsHasLineToGoal"/>. Made once, not per call.
    /// </summary>
    private SharedInteractionSystem.Ignored _ksIsGoal = default!;

    /// <summary>
    ///     A path on towards where it is going. In range already, and only short of a line of sight or of fire
    ///         (<see cref="NPCSteeringComponent.ArriveOnLineOfSight"/>), that is all the way there: one to within range ended on
    ///         the tile it stood on, was done with at once and asked for again, and it stood there for good.
    /// </summary>
    /// <remarks>
    ///     It stops wherever it gets its line, so up to something solid, which there is no path into, does as well. Only then is a
    ///         second search worth its cost: a goal it could stand on and has no path to has none to next to it either. With no line
    ///         from there either, the stuck check gives the move up.
    /// </remarks>
    private async Task<PathResultEvent> KsGetPathOn(EntityUid uid,
        NPCSteeringComponent steering,
        EntityCoordinates start,
        EntityCoordinates destination,
        float targetDistance,
        PathFlags flags,
        CancellationToken cancelToken)
    {
        var range = steering.ArriveOnLineOfSight && targetDistance <= steering.Range ? 0f : steering.Range;
        var mayEndNextTo = steering.ArriveOnLineOfSight && range < KsNextToRange;

        var result = await _pathfindingSystem.GetPathSafe(uid, start, destination, range, cancelToken, flags);
        if (result.Result != PathResult.NoPath ||
            !mayEndNextTo ||
            cancelToken.IsCancellationRequested ||
            TerminatingOrDeleted(uid) ||
            TerminatingOrDeleted(destination.EntityId) ||
            _pathfindingSystem.KsCanStandAt(uid, destination, flags))
            return result;

        return await _pathfindingSystem.GetPathSafe(uid, start, destination, KsNextToRange, cancelToken, flags);
    }

    /// <summary>
    ///     Whether it is on another tile than when it last counted as getting anywhere. Going from one end of its own tile to the
    ///         other, as a path that ends where it began has it do, is not.
    /// </summary>
    private static bool KsHasLeftStuckTile(NPCSteeringComponent steering, EntityCoordinates ourCoordinates)
    {
        var lastCoordinates = steering.LastStuckCoordinates;

        return lastCoordinates.EntityId != ourCoordinates.EntityId ||
            lastCoordinates.Position.Floored() != ourCoordinates.Position.Floored();
    }

    /// <summary>
    ///     Whether it has got nowhere for as long as the stuck check in <see cref="TrySeek"/> takes to give a move up.
    /// </summary>
    private bool KsIsStuckForGood(NPCSteeringComponent steering, float moveSpeed)
    {
        var maxStuckTime = MathF.Max(1f, NPCSteeringComponent.StuckDistance / moveSpeed * 1.2f);

        return AntiStuck && (_timing.CurTime - steering.LastStuckTime).TotalSeconds > maxStuckTime * 3f;
    }
}
