using Content.Shared.Body;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;

namespace Content.Shared._KS14.Klovnmed.OrganSlotBlock;

/// <summary>
///     Keeps the slots an attached <see cref="KsOrganSlotBlockComponent"/> organ blocks empty.
/// </summary>
public sealed partial class KsOrganSlotBlockSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventorySystem = default!;

    [SubscribeLocalEvent]
    private void OnGotInserted(Entity<KsOrganSlotBlockComponent> entity, ref OrganGotInsertedEvent args)
    {
        var slotEnumerator = _inventorySystem.GetSlotEnumerator(args.Target, entity.Comp.Slots);
        while (slotEnumerator.NextItem(out _, out var slot))
            _inventorySystem.TryUnequip(args.Target, slot.Name, force: true, predicted: true);
    }

    [SubscribeLocalEvent]
    private void OnEquipAttempt(Entity<KsOrganSlotBlockComponent> entity, ref BodyRelayedEvent<IsEquippingTargetAttemptEvent> args)
    {
        if (args.Args.Cancelled || (args.Args.SlotFlags & entity.Comp.Slots) == 0)
            return;

        args.Args.Reason = "ks-organ-slot-block-blocked";
        args.Args.Cancel();
    }
}
