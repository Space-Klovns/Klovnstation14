using Content.Server.Construction.Components;
using Content.Shared._KS14.Construction;
using Content.Shared.Construction;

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

    private void RaiseNodeChangeEvent(EntityUid uid, ConstructionGraphNode? node)
    {
        var ev = new KsConstructionNodeChangedEvent(node);
        RaiseLocalEvent(uid, ref ev);
    }
}
