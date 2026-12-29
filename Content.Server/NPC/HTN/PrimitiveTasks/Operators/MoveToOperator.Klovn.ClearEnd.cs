using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Robust.Shared.Map;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators;

public sealed partial class MoveToOperator
{
    /// <summary>
    ///     How near a path gets to something solid, a turret say, which it can go up to and not into.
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
    ///     How near to ask for a path, to be within <paramref name="range"/> at the end of it. Not nearer than
    ///         <see cref="KsNextToRange"/>, which there may be no way to be.
    /// </summary>
    private static float KsGetPathRange(float range)
    {
        return range <= KsNextToRange ? range : MathF.Max(KsNextToRange, range - NPCSteeringSystem.KsPlannedRangeMargin);
    }

    /// <summary>
    ///     Whether <paramref name="path"/> ends where <see cref="RequireLosForRangeCheck"/> is met: a clear line, or shot, to
    ///         <paramref name="targetCoordinates"/> within <paramref name="range"/>. One that does not, planned as if it
    ///         did, left an NPC at a shut door with a plan to stand there, over and over, and nothing else got a turn.
    /// </summary>
    private bool KsEndsClear(EntityUid ownerUid, List<PathPoly> path, EntityCoordinates targetCoordinates, float range)
    {
        if (path.Count == 0)
            return false;

        var endMapCoordinates = _transform.ToMapCoordinates(path[^1].Coordinates);
        var targetMapCoordinates = _transform.ToMapCoordinates(targetCoordinates);
        var distance = _ksPlanetWrap.Delta(endMapCoordinates, targetMapCoordinates).Length();

        return IsClear(ownerUid, targetCoordinates.EntityId, endMapCoordinates, targetMapCoordinates, distance, range);
    }

    /// <summary>
    ///     A path all the way to <paramref name="targetCoordinates"/>, or, with something solid there, to next to it. For when
    ///         <paramref name="path"/>, asked for to within <paramref name="pathRange"/>, is no good: one that stops short
    ///         ends with no clear line (with a shut door between them, it is this side of the door), or there is none, as a
    ///         clear line that runs out just short of something solid leaves nowhere to stand that near it.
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

        if (path.Result == PathResult.Path)
        {
            path = await _pathfind.GetPath(ownerUid, ownerCoordinates, targetCoordinates, 0f, cancelToken, flags);
            if (path.Result == PathResult.Path || KsIsGone(ownerUid, targetCoordinates))
                return path;
        }

        if (range < KsNextToRange)
            return path;

        var nextToPath = await _pathfind.GetPath(ownerUid, ownerCoordinates, targetCoordinates, KsNextToRange, cancelToken, flags);
        return nextToPath.Result == PathResult.Path && !KsIsGone(ownerUid, targetCoordinates) && KsEndsClear(ownerUid, nextToPath.Path, targetCoordinates, range)
            ? nextToPath
            : path;
    }
}
