using Content.Server.Construction.Components;
using Content.Shared._KS14.Construction;
using Content.Shared.Construction;
using Content.Shared.Construction.Steps;

namespace Content.Server.Construction;

public sealed partial class ConstructionSystem
{
    private void InitializeKlovn()
    {
        SubscribeLocalEvent<ConstructionComponent, ComponentShutdown>(OnConstructionShutdown);
    }

    private void OnConstructionShutdown(Entity<ConstructionComponent> entity, ref ComponentShutdown args)
    {
        RaiseNodeChangeEvent(entity, null);
    }

    public static void SetEdgeIndex(ConstructionComponent component, int? value) => component.EdgeIndex = value;

    /// <summary>
    ///     Makes the next interaction go down edge <paramref name="index"/>: from its first step, unless it is the edge
    ///         already under way.
    /// </summary>
    public static void KsSelectEdge(ConstructionComponent component, int index)
    {
        if (component.EdgeIndex != index)
            component.StepIndex = 0;

        component.EdgeIndex = index;
    }

    /// <summary>
    ///     Lets go of an edge entered by a first step that was then cancelled, so that the node's other edges can be taken
    ///         again. An edge with a step done keeps its place: what that step used up is not given back.
    /// </summary>
    /// <param name="cancelledStep">The step that was cancelled, if known. An edge picked since then is kept.</param>
    private void KsLeaveUnbegunEdge(Entity<ConstructionComponent> entity, ConstructionGraphStep? cancelledStep)
    {
        if (entity.Comp.StepIndex != 0)
            return;

        if (cancelledStep != null &&
            GetCurrentEdge(entity.Owner, entity.Comp) is { } edge &&
            GetStepFromEdge(edge, 0) != cancelledStep)
        {
            return;
        }

        entity.Comp.EdgeIndex = null;
    }

    /// <summary>
    ///     Announces the entity's new node, after that node's actions ran. An action may have moved the entity on to
    ///         another node (<see cref="_KS14.Construction.Completions.SetNode"/>), which was then announced already:
    ///         announcing this one too would leave everyone listening on a node the entity has left.
    /// </summary>
    private void RaiseNodeChangeEvent(Entity<ConstructionComponent> entity, ConstructionGraphNode? node)
    {
        if (node != null && entity.Comp.Node != node.Name)
            return;

        var ev = new KsConstructionNodeChangedEvent(node);
        RaiseLocalEvent(entity, ref ev);
    }
}
