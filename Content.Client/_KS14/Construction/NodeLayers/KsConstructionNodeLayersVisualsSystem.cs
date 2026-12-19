using Content.Shared._KS14.Construction.NodeLayers;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Construction.NodeLayers;

/// <summary>
///     Shows the sprite layers of the node a <see cref="KsConstructionNodeLayersComponent"/> is on, and hides the rest.
/// </summary>
public sealed partial class KsConstructionNodeLayersVisualsSystem : EntitySystem
{
    [Dependency] private SpriteSystem _spriteSystem = default!;

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsConstructionNodeLayersComponent> entity, ref ComponentStartup args)
    {
        UpdateLayers(entity);
    }

    [SubscribeLocalEvent]
    private void OnAfterHandleState(Entity<KsConstructionNodeLayersComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        UpdateLayers(entity);
    }

    private void UpdateLayers(Entity<KsConstructionNodeLayersComponent> entity)
    {
        if (!TryComp<SpriteComponent>(entity, out var spriteComponent))
            return;

        foreach (var (node, layers) in entity.Comp.Layers)
        {
            var visible = node == entity.Comp.Node;
            foreach (var layer in layers)
            {
                if (_spriteSystem.LayerMapTryGet((entity.Owner, spriteComponent), layer, out var index, false))
                    _spriteSystem.LayerSetVisible((entity.Owner, spriteComponent), index, visible);
            }
        }
    }
}
