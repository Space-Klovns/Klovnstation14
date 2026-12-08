using Content.Shared.Construction;
using Content.Server.Construction;
using Content.Server.Construction.Components;

namespace Content.Server._KS14.Construction.Completions;

/// <summary>
///     Naively sets current node of the construction graph.
/// </summary>
[DataDefinition]
public sealed partial class SetNode : IGraphAction
{
    [Dependency] private ConstructionSystem _constructionSystem = default!;

    /// <summary>
    ///     Node ID.
    /// </summary>
    [DataField(required: true)] public string Node = "";
    [DataField] public bool PerformActions = true;

    /// <summary>
    ///     From a transient node: once back on <see cref="Node"/>, start the edge that led here again with what the
    ///     user holds, for as long as that edge's conditions allow. Moving, or cancelling the do-after, stops it.
    /// </summary>
    [DataField] public bool RepeatEdge;

    public void PerformAction(EntityUid uid, EntityUid? userUid, IEntityManager entityManager)
    {
        if (!entityManager.TryGetComponent<ConstructionComponent>(uid, out var constructionComponent))
            return;

        var previousNode = constructionComponent.Node;

        _constructionSystem.ChangeNode(uid, userUid, Node, performActions: PerformActions, constructionComponent);
        _constructionSystem.ResetEdge(uid, construction: constructionComponent);

        if (RepeatEdge && userUid is { } user)
            _constructionSystem.KsTryRepeatEdge(uid, user, previousNode, constructionComponent);
    }
}
