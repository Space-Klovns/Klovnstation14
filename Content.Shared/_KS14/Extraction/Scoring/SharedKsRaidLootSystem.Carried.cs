using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.Extraction.Scoring;

public abstract partial class SharedKsRaidLootSystem
{
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private EntityQuery<ContainerManagerComponent> _containerManagerQuery = default!;

    /// <summary>
    ///     What the mob carries: whatever is in its hands and worn slots, and everything inside those at any depth
    ///         (not its organs, implants or body parts). Parents come before what they hold. Loot or not: the caller
    ///         filters. The one definition of "on the player", for the window and for the server's check of a sale.
    ///         What is queued for deletion (sold this tick) is left out, with what it holds.
    /// </summary>
    public void CollectCarried(EntityUid userUid, List<KsRaidCarriedItem> carried)
    {
        foreach (var heldUid in _handsSystem.EnumerateHeld(userUid))
        {
            CollectTree(heldUid, parentUid: null, slotId: null, inHand: true, depth: 0, carried);
        }

        if (!TryComp<InventoryComponent>(userUid, out var inventoryComponent))
            return;

        var slotEnumerator = new InventorySystem.InventorySlotEnumerator(inventoryComponent, SlotFlags.All);
        while (slotEnumerator.NextItem(out var wornUid, out var slot))
        {
            CollectTree(wornUid, parentUid: null, slot.Name, inHand: false, depth: 0, carried);
        }
    }

    /// <summary>
    ///     What the entity's units fetch before the hatch's rate: unit price times loot units. Zero if it is no loot.
    /// </summary>
    public double GetSaleValue(EntityUid uid)
    {
        return GetUnitPrice(uid) * GetLoot(uid);
    }

    private void CollectTree(EntityUid uid, EntityUid? parentUid, string? slotId, bool inHand, int depth, List<KsRaidCarriedItem> carried)
    {
        if (EntityManager.IsQueuedForDeletion(uid))
            return;

        carried.Add(new KsRaidCarriedItem(uid, parentUid, slotId, inHand, depth));

        if (!_containerManagerQuery.TryComp(uid, out var containerManagerComponent))
            return;

        foreach (var container in _containerSystem.GetAllContainers(uid, containerManager: containerManagerComponent))
        {
            foreach (var containedUid in container.ContainedEntities)
            {
                CollectTree(containedUid, uid, container.ID, inHand: false, depth + 1, carried);
            }
        }
    }
}
