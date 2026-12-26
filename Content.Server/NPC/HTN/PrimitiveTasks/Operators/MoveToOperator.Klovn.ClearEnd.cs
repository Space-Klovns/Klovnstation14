using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators;

public sealed partial class MoveToOperator
{
    /// <summary>
    ///     Whether <paramref name="path"/> ends where <see cref="RequireLosForRangeCheck"/> is met: a clear line, or shot, to
    ///         <paramref name="targetMapCoordinates"/> within <paramref name="range"/>. One that does not, planned as if it
    ///         did, left an NPC at a shut door with a plan to stand there, over and over, and nothing else got a turn.
    /// </summary>
    private bool KsEndsClear(EntityUid ownerUid, List<PathPoly> path, MapCoordinates targetMapCoordinates, float range)
    {
        if (path.Count == 0)
            return false;

        var endMapCoordinates = _transform.ToMapCoordinates(path[^1].Coordinates);
        var distance = _ksPlanetWrap.Delta(endMapCoordinates, targetMapCoordinates).Length();

        return IsClear(ownerUid, endMapCoordinates, targetMapCoordinates, distance, range);
    }
}
