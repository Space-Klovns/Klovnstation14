namespace Content.Shared._KS14.Construction.NodeLayers;

/// <summary>
///     Mirrors the construction node of a <see cref="KsConstructionNodeLayersComponent"/> for the client, which shows
///         the node's layers.
/// </summary>
public sealed partial class KsConstructionNodeLayersSystem : EntitySystem
{
    /// <summary>
    ///     Raised on the server, which runs construction.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnNodeChanged(Entity<KsConstructionNodeLayersComponent> entity, ref KsConstructionNodeChangedEvent args)
    {
        var node = args.NewNode is { } newNode && entity.Comp.Layers.ContainsKey(newNode.Name) ? newNode.Name : null;
        if (entity.Comp.Node == node)
            return;

        entity.Comp.Node = node;
        Dirty(entity);
    }
}
