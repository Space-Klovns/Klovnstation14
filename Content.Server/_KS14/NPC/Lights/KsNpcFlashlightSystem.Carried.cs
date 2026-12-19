using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Light.Components;

namespace Content.Server._KS14.NPC.Lights;

/// <summary>
///     Which light a <see cref="KsNpcFlashlightComponent"/> NPC wears: looked for once on map init, then kept as it equips
///         and unequips things, rather than searched for every check.
/// </summary>
public sealed partial class KsNpcFlashlightSystem
{
    [Dependency] private InventorySystem _inventorySystem = default!;

    /// <summary>
    ///     The first light worn in one of its slots, or none.
    /// </summary>
    private void FindCarriedLight(Entity<KsNpcFlashlightComponent> entity)
    {
        entity.Comp.LightUid = null;

        var slotEnumerator = _inventorySystem.GetSlotEnumerator(entity.Owner, entity.Comp.Slots);
        while (slotEnumerator.NextItem(out var itemUid))
        {
            if (!_handheldLightQuery.HasComp(itemUid))
                continue;

            entity.Comp.LightUid = itemUid;
            return;
        }
    }

    // Class event: the engine has Entity<T> handlers only for ref events (RA0054), so this keeps the (uid, component, args) shape.
    [SubscribeLocalEvent]
    private void OnDidEquip(EntityUid uid, KsNpcFlashlightComponent component, DidEquipEvent args)
    {
        if (component.LightUid == null
            && (args.SlotFlags & component.Slots) != 0
            && _handheldLightQuery.HasComp(args.Equipment))
            component.LightUid = args.Equipment;
    }

    /// <summary>
    ///     A light taken off it, lit or not, is left as it is; it only stops being the NPC's to switch. Another it still
    ///         wears takes over.
    /// </summary>
    // Class event: the engine has Entity<T> handlers only for ref events (RA0054), so this keeps the (uid, component, args) shape.
    [SubscribeLocalEvent]
    private void OnDidUnequip(EntityUid uid, KsNpcFlashlightComponent component, DidUnequipEvent args)
    {
        if (args.Equipment == component.LightUid)
            FindCarriedLight((uid, component));
    }
}
