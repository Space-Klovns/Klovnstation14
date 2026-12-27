using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators;

public sealed partial class MoveToOperator
{
    /// <summary>
    ///     How near a path gets to something solid, a turret say, which it can go up to and not into. Also as far from the
    ///         target as steering lets a path end (<c>NPCSteeringComponent.RepathRange</c>): see <see cref="KsEndsClear"/>.
    /// </summary>
    private const float KsNextToRange = 1.5f;

    /// <summary>
    ///     Whether there is nobody left to plan for, or nothing to walk to: either may be deleted while a path is worked out.
    /// </summary>
    private bool KsIsGone(EntityUid ownerUid, EntityCoordinates targetCoordinates)
    {
        return _entManager.Deleted(ownerUid) || _entManager.Deleted(targetCoordinates.EntityId);
    }

    /// <summary>
    ///     Whether <paramref name="path"/> ends where <see cref="RequireLosForRangeCheck"/> is met, and is one steering keeps.
    ///         Steering asks again at once, for a path all the way, instead of one that ends further from the target than
    ///         <see cref="KsNextToRange"/>. There is none onto something solid: planned to a turret's range, an NPC gave up a
    ///         few steps on, raised its gun again with the next plan, and so on, twice a second.
    /// </summary>
    private bool KsEndsClear(EntityUid ownerUid, List<PathPoly> path, EntityCoordinates targetCoordinates, float range)
    {
        return KsHasClearEnd(ownerUid, path, targetCoordinates, range, out var distance) && distance <= KsNextToRange;
    }

    /// <summary>
    ///     Whether <paramref name="path"/> ends where <see cref="RequireLosForRangeCheck"/> is met: a clear line, or shot, to
    ///         <paramref name="targetCoordinates"/> within <paramref name="range"/>. One that does not, planned as if it
    ///         did, left an NPC at a shut door with a plan to stand there, over and over, and nothing else got a turn.
    /// </summary>
    private bool KsHasClearEnd(EntityUid ownerUid, List<PathPoly> path, EntityCoordinates targetCoordinates, float range, out float distance)
    {
        distance = 0f;
        if (path.Count == 0)
            return false;

        var endMapCoordinates = _transform.ToMapCoordinates(path[^1].Coordinates);
        var targetMapCoordinates = _transform.ToMapCoordinates(targetCoordinates);
        distance = _ksPlanetWrap.Delta(endMapCoordinates, targetMapCoordinates).Length();

        return IsClear(ownerUid, targetCoordinates.EntityId, endMapCoordinates, targetMapCoordinates, distance, range);
    }

    /// <summary>
    ///     A path all the way to <paramref name="targetCoordinates"/>, or, with something solid there, to next to it. For when
    ///         <paramref name="path"/>, asked for to within <paramref name="pathRange"/>, is no good (<see cref="KsEndsClear"/>):
    ///         one that stops short ends with no clear line (with a shut door between them, it is this side of the door) or
    ///         further off than steering keeps, or there is none, as a clear line that runs out just short of something solid
    ///         leaves nowhere to stand that near it. With no way right up to it, one that ends with a clear line does after all.
    /// </summary>
    private async Task<PathResultEvent> KsGetPathUpTo(NPCBlackboard blackboard,
        PathResultEvent path,
        float pathRange,
        EntityCoordinates ownerCoordinates,
        EntityCoordinates targetCoordinates,
        float range,
        CancellationToken cancelToken)
    {
        var ownerUid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var flags = _pathfind.GetFlags(blackboard);

        // With no path to within as far as next to it or further, there is none any nearer either.
        if (path.Result != PathResult.Path && pathRange >= KsNextToRange)
            return path;

        PathResultEvent? shortPath = null;
        if (path.Result == PathResult.Path)
        {
            if (KsHasClearEnd(ownerUid, path.Path, targetCoordinates, range, out _))
                shortPath = path;

            path = await _pathfind.GetPath(ownerUid, ownerCoordinates, targetCoordinates, 0f, cancelToken, flags);
            if (path.Result == PathResult.Path || KsIsGone(ownerUid, targetCoordinates))
                return path;
        }

        if (range < KsNextToRange)
            return shortPath ?? path;

        var nextToPath = await _pathfind.GetPath(ownerUid, ownerCoordinates, targetCoordinates, KsNextToRange, cancelToken, flags);
        return nextToPath.Result == PathResult.Path && !KsIsGone(ownerUid, targetCoordinates) && KsHasClearEnd(ownerUid, nextToPath.Path, targetCoordinates, range, out _)
            ? nextToPath
            : shortPath ?? path;
    }
}
