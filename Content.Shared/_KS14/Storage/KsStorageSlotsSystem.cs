using System.Diagnostics.CodeAnalysis;
using Content.Shared.ActionBlocker;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Storage;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.Storage;

/// <summary>
///     Acts on clicks in a storage window's slot row. Raised predictively by the client and handled here, so taking,
///         filling from and inserting into a slotted item is as instant as it is for stored items.
/// </summary>
public sealed partial class KsStorageSlotsSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeAllEvent<KsStorageInteractWithSlotItemEvent>(OnInteractWithSlotItem);
        SubscribeAllEvent<KsStorageInsertIntoSlotEvent>(OnInsertIntoSlot);
    }

    /// <summary>
    ///     Whether this container is one of its owner's shown slots, so what is in it is reached through the storage window
    ///         as stored items are.
    /// </summary>
    public static bool IsShownSlot(IEntityManager entityManager, BaseContainer container)
    {
        if (!entityManager.TryGetComponent<KsStorageSlotsComponent>(container.Owner, out var slots))
            return false;

        foreach (var entry in slots.Slots)
        {
            if (entry.Slot == container.ID)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The shown slot holding this item, if any.
    /// </summary>
    public bool TryGetShownSlot(Entity<KsStorageSlotsComponent> storage, EntityUid item, [NotNullWhen(true)] out ItemSlot? slot)
    {
        foreach (var entry in storage.Comp.Slots)
        {
            if (_itemSlotsSystem.TryGetSlot(storage.Owner, entry.Slot, out slot) && slot.Item == item)
                return true;
        }

        slot = null;
        return false;
    }

    private void OnInteractWithSlotItem(KsStorageInteractWithSlotItemEvent msg, EntitySessionEventArgs args)
    {
        if (!ValidateInput(args, msg.Storage, out var player, out var storage)
            || !TryGetEntity(msg.Item, out var item)
            || !TryGetShownSlot(storage, item.Value, out var slot)
            || !_actionBlockerSystem.CanInteract(player, item)) // as storage's own clicks: the item itself must be interactable
            return;

        if (!_handsSystem.TryGetActiveItem(player.AsNullable(), out var held))
        {
            _itemSlotsSystem.TryEjectToHands(storage.Owner, slot, player.Owner, excludeUserAudio: true);
            return;
        }

        _interactionSystem.InteractUsing(player.Owner, held.Value, item.Value, Transform(item.Value).Coordinates, checkCanInteract: false);
    }

    private void OnInsertIntoSlot(KsStorageInsertIntoSlotEvent msg, EntitySessionEventArgs args)
    {
        if (!ValidateInput(args, msg.Storage, out var player, out var storage)
            || !_handsSystem.TryGetActiveItem(player.AsNullable(), out var held))
            return;

        foreach (var entry in storage.Comp.Slots)
        {
            if (_itemSlotsSystem.TryGetSlot(storage.Owner, entry.Slot, out var slot)
                && _itemSlotsSystem.CanInsert(storage.Owner, held.Value, player.Owner, slot)
                && _itemSlotsSystem.TryInsertFromHand(storage.Owner, slot, player.Owner, player.Comp, excludeUserAudio: true))
                return;
        }
    }

    /// <summary>
    ///     As storage's own clicks: a player with hands, who has this storage's window open and can interact with it.
    /// </summary>
    private bool ValidateInput(EntitySessionEventArgs args, NetEntity netStorage, out Entity<HandsComponent> player, out Entity<KsStorageSlotsComponent> storage)
    {
        player = default;
        storage = default;

        if (args.SenderSession.AttachedEntity is not { } playerUid
            || !TryComp<HandsComponent>(playerUid, out var hands) || hands.Count == 0
            || !TryGetEntity(netStorage, out var storageUid)
            || !TryComp<KsStorageSlotsComponent>(storageUid, out var slots)
            || !_userInterfaceSystem.IsUiOpen(storageUid.Value, StorageComponent.StorageUiKey.Key, playerUid)
            || !_actionBlockerSystem.CanInteract(playerUid, storageUid))
            return false;

        player = (playerUid, hands);
        storage = (storageUid.Value, slots);
        return true;
    }
}
