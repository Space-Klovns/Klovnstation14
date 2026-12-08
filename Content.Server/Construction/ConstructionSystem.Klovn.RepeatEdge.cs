using Content.Server.Construction.Components;
using Content.Shared.Interaction;

namespace Content.Server.Construction;

public sealed partial class ConstructionSystem
{
    /// <summary>
    ///     KS14: starts the current node's edge to <paramref name="targetNode"/> again, with whatever the user holds,
    ///     as if they had used it on the entity once more. For steps that repeat until done, such as tending wounds:
    ///     the edge's conditions decide when that is. Does nothing if the edge isn't open, the user isn't holding
    ///     something that works for its step, or they're out of reach.
    /// </summary>
    /// <returns>Whether the interaction was queued.</returns>
    public bool KsTryRepeatEdge(EntityUid uid, EntityUid userUid, string targetNode, ConstructionComponent? construction = null)
    {
        if (!Resolve(uid, ref construction) ||
            GetCurrentNode(uid, construction) is not { } node ||
            _handsSystem.GetActiveItem(userUid) is not { } usedUid ||
            !_interactionSystem.InRangeUnobstructed(userUid, uid))
            return false;

        int? edgeIndex = null;
        for (var i = 0; i < node.Edges.Count; i++)
        {
            if (node.Edges[i].Target != targetNode)
                continue;

            edgeIndex = i;
            break;
        }

        if (edgeIndex == null)
            return false;

        construction.EdgeIndex = edgeIndex;
        construction.StepIndex = 0;

        var ev = new InteractUsingEvent(userUid, usedUid, uid, Transform(uid).Coordinates);
        if (HandleEvent(uid, ev, true, construction) != HandleResult.Validated)
        {
            construction.EdgeIndex = null;
            return false;
        }

        construction.InteractionQueue.Enqueue(ev);
        if (_queuedUpdates.Add(uid))
            _constructionUpdateQueue.Enqueue(uid);

        return true;
    }
}
