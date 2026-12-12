using Content.Client.Storage;
using Content.Shared._KS14.Storage;
using Content.Shared.Storage;
using Robust.Shared.Containers;

namespace Content.Client._KS14.Storage;

/// <summary>
///     Tells an open storage window to redraw its slot row when something goes into or comes out of one of the shown
///         slots, so the row is rebuilt on a change rather than checked every frame.
/// </summary>
public sealed partial class KsStorageSlotsRefreshSystem : EntitySystem
{
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    [SubscribeLocalEvent]
    private void OnSlotItemInserted(Entity<KsStorageSlotsComponent> entity, ref EntInsertedIntoContainerMessage args)
    {
        RefreshWindow(entity, args.Container);
    }

    [SubscribeLocalEvent]
    private void OnSlotItemRemoved(Entity<KsStorageSlotsComponent> entity, ref EntRemovedFromContainerMessage args)
    {
        RefreshWindow(entity, args.Container);
    }

    private void RefreshWindow(Entity<KsStorageSlotsComponent> entity, BaseContainer container)
    {
        if (!KsStorageSlotsSystem.IsShownSlot(EntityManager, container))
            return;

        if (_userInterfaceSystem.TryGetOpenUi<StorageBoundUserInterface>(entity.Owner, StorageComponent.StorageUiKey.Key, out var storageBui))
            storageBui.Refresh();
    }
}
