using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Storage;

namespace Content.Shared._KS14.Storage.RadialPick;

/// <inheritdoc cref="KsStorageRadialPickComponent"/>
public sealed partial class KsStorageRadialPickSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    [Dependency] private EntityQuery<StorageComponent> _storageQuery = default!;

    [SubscribeLocalEvent]
    private void OnActivate(Entity<KsStorageRadialPickComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled ||
            !args.Complex ||
            !_storageQuery.TryComp(entity, out var storageComponent) ||
            storageComponent.Container.ContainedEntities.Count == 0)
        {
            return;
        }

        _userInterfaceSystem.OpenUi(entity.Owner, KsStorageRadialPickUiKey.Key, args.User);
        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnPick(Entity<KsStorageRadialPickComponent> entity, ref KsStorageRadialPickMessage args)
    {
        if (!TryGetEntity(args.Item, out var itemUid) ||
            !_storageQuery.TryComp(entity, out var storageComponent) ||
            !storageComponent.Container.Contains(itemUid.Value))
        {
            return;
        }

        _handsSystem.PickupOrDrop(args.Actor, itemUid.Value);
        _userInterfaceSystem.CloseUi(entity.Owner, KsStorageRadialPickUiKey.Key, args.Actor);
    }
}
