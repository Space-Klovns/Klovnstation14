using Content.Shared.Item;
using Robust.Client.GameObjects;
using Robust.Shared.Containers;

namespace Content.Client._KS14.Items;

/// <summary>
///     Draws the item put down last over the others at its depth, wherever on screen it is, as one put down on a pile is
///         on top of it. Only one put down (out of a hand or a container, into the world): one pulled or kicked along
///         keeps sorting by its place on screen.
/// </summary>
public sealed partial class KsItemPileOrderSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _containerSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    [SubscribeLocalEvent]
    private void OnItemParentChanged(Entity<ItemComponent> entity, ref EntParentChangedMessage args)
    {
        if (_containerSystem.IsEntityInContainer(entity) || !_spriteQuery.TryComp(entity, out var spriteComponent))
            return;

        spriteComponent.RenderOrder = EntityManager.CurrentTick.Value;
    }
}
