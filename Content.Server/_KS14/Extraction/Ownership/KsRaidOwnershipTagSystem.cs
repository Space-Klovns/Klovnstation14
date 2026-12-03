using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Mobs;
using Content.Shared.Standing;
using Content.Shared._Trauma.Hands;
using Robust.Shared.Containers;

namespace Content.Server._KS14.Extraction.Ownership;

/// <summary>
///     Stamps what a raid body holds, wears or carries when it dies, so its player's next body can't take it back.
///         Giving a body to a player (<see cref="KsRaidOwnershipSystem.SetOwner"/>) is left to the raid rule.
/// </summary>
public sealed partial class KsRaidOwnershipTagSystem : EntitySystem
{
    [Dependency] private KsRaidOwnershipSystem _ownershipSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;

    // Class event: the engine has Entity<T> handlers only for ref events (RA0054), so this keeps the (uid, component, args) shape.
    [SubscribeLocalEvent]
    private void OnDidEquip(EntityUid uid, KsRaidBodyComponent component, DidEquipEvent args)
    {
        _ownershipSystem.Stamp(args.Equipment, (uid, component));
    }

    // Class event, see above.
    [SubscribeLocalEvent]
    private void OnDidEquipHand(EntityUid uid, KsRaidBodyComponent component, DidEquipHandEvent args)
    {
        _ownershipSystem.Stamp(args.Equipped, (uid, component));
    }

    /// <summary>
    ///     A body that goes down drops what it holds before <see cref="MobStateChangedEvent"/> is raised, so the
    ///         contents of a dropped bag are stamped here, while it is still held. The bag itself is stamped on pickup.
    /// </summary>
    [SubscribeLocalEvent(before: [typeof(PredictedHandsSystem)])]
    private void OnDropHandItems(Entity<KsRaidBodyComponent> body, ref DropHandItemsEvent args)
    {
        foreach (var heldUid in _handsSystem.EnumerateHeld(body.Owner))
        {
            StampWithContents(heldUid, body);
        }
    }

    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<KsRaidBodyComponent> body, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        // Hand items already dropped by now carry their equip stamp.
        foreach (var itemUid in _inventorySystem.GetHandOrInventoryEntities(body.Owner))
        {
            StampWithContents(itemUid, body);
        }
    }

    private void StampWithContents(EntityUid itemUid, Entity<KsRaidBodyComponent> body)
    {
        _ownershipSystem.Stamp(itemUid, body);

        if (!TryComp<ContainerManagerComponent>(itemUid, out var containerManagerComponent))
            return;

        foreach (var container in _containerSystem.GetAllContainers(itemUid, containerManager: containerManagerComponent))
        {
            foreach (var containedUid in container.ContainedEntities)
            {
                StampWithContents(containedUid, body);
            }
        }
    }
}
