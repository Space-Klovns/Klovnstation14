using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators;

public sealed partial class MoveToOperator
{
    /// <summary>
    ///     How near a path gets to something solid, a turret say, which it can go up to and not into.
    /// </summary>
    private const float KsNextToRange = 1.5f;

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
    ///         one that stops short ends with no clear line: with a shut door between them, it is this side of the door.
    /// </summary>
    private async Task<PathResultEvent> KsGetPathUpTo(NPCBlackboard blackboard,
        EntityCoordinates ownerCoordinates,
        EntityCoordinates targetCoordinates,
        float range,
        CancellationToken cancelToken)
    {
        var ownerUid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var flags = _pathfind.GetFlags(blackboard);

        var path = await _pathfind.GetPath(ownerUid, ownerCoordinates, targetCoordinates, 0f, cancelToken, flags);
        if (path.Result == PathResult.Path || range < KsNextToRange)
            return path;

        var nextToPath = await _pathfind.GetPath(ownerUid, ownerCoordinates, targetCoordinates, KsNextToRange, cancelToken, flags);
        return nextToPath.Result == PathResult.Path && KsEndsClear(ownerUid, nextToPath.Path, targetCoordinates, range)
            ? nextToPath
            : path;
    }
}
