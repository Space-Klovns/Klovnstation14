using Content.Server._Starlight.Plumbing.Nodes;
using Content.Server.NodeContainer.EntitySystems;
using Content.Shared.NodeContainer;

namespace Content.Server._KS14.Plumbing.Manifold;

/// <summary>
///     Makes all layers of a fluid duct manifold reachable from one another, like the gas pipe manifold.
/// </summary>
public sealed partial class KsFluidDuctManifoldSystem : EntitySystem
{
    [Dependency] private NodeContainerSystem _nodeContainerSystem = default!;

    [SubscribeLocalEvent]
    private void OnComponentInit(Entity<KsFluidDuctManifoldComponent> entity, ref ComponentInit args)
    {
        if (!TryComp<NodeContainerComponent>(entity, out var container))
            return;

        foreach (var inletName in entity.Comp.InletNames)
        {
            if (!_nodeContainerSystem.TryGetNode<PlumbingNode>(container, inletName, out var inlet))
                continue;

            foreach (var outletName in entity.Comp.OutletNames)
            {
                if (!_nodeContainerSystem.TryGetNode<PlumbingNode>(container, outletName, out var outlet))
                    continue;

                inlet.AddAlwaysReachable(outlet);
                outlet.AddAlwaysReachable(inlet);
            }
        }
    }
}
