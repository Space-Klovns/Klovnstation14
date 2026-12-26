using System.Linq;
using Content.Shared._KS14.Station;
using Content.Shared.Access.Systems;
using Content.Shared.Clothing.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Interaction.Components;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Roles;
using Robust.Shared.Containers;

namespace Content.Server.Clothing.Systems;

// Clearing the target before an outfit, and what is done with the outfit once it is on.
public sealed partial class OutfitSystem
{
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedIdCardSystem _idCardSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<AttachedClothingComponent> _attachedClothingQuery = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;
    [Dependency] private EntityQuery<UnremoveableComponent> _unremoveableQuery = default!;

    /// <summary>
    ///     Drops everything the target holds and wears at its feet. Worn items that are deleted by being taken off leave
    ///     their contents behind; held items that can't be let go of stay in hand.
    /// </summary>
    private void StripOutfit(Entity<InventoryComponent> target)
    {
        if (TryComp<HandsComponent>(target, out var handsComponent))
            _handSystem.DropAll((target, handsComponent), checkActionBlocker: false);

        if (!_invSystem.TryGetSlots(target, out var slots))
            return;

        // All of them before any is taken off: taking one off also takes off the slots that depend on it.
        foreach (var slot in slots)
        {
            if (_invSystem.TryGetSlotEntity(target, slot.Name, out var wornUid, target.Comp) &&
                _unremoveableQuery.TryComp(wornUid, out var unremoveableComponent) &&
                unremoveableComponent.DeleteOnDrop)
            {
                DropContents(wornUid.Value, target);
            }
        }

        foreach (var slot in slots)
        {
            _invSystem.TryUnequip(target, slot.Name, silent: true, force: true, inventory: target.Comp);
        }
    }

    /// <summary>
    ///     Puts the items inside something beside the target. What isn't an item (actions, solutions) and a suit's own
    ///     helmet are part of it, and go with it.
    /// </summary>
    private void DropContents(EntityUid containerUid, EntityUid targetUid)
    {
        if (!TryComp<ContainerManagerComponent>(containerUid, out var containerManagerComponent))
            return;

        foreach (var container in _containerSystem.GetAllContainers(containerUid, containerManagerComponent).ToArray())
        {
            foreach (var containedUid in container.ContainedEntities.ToArray())
            {
                if (_itemQuery.HasComp(containedUid) && !_attachedClothingQuery.HasComp(containedUid))
                    _transformSystem.DropNextTo(containedUid, targetUid);
            }
        }
    }

    /// <summary>
    ///     Equips the job's role loadout, if the outfit is a job's, and then the outfit, in the order a spawn does:
    ///     the loadout usually brings the bag that the outfit's items go in.
    /// </summary>
    private void EquipOutfit(EntityUid targetUid, StartingGearPrototype startingGear, KsGearPlacement placement)
    {
        // The target keeps its name: the role's name is for a new character.
        if (TryGetOutfitLoadout(targetUid, startingGear, out var roleLoadout, out var roleLoadoutPrototype))
            _spawningSystem.EquipRoleLoadout(targetUid, roleLoadout, roleLoadoutPrototype, applyName: false, placement: placement);

        _spawningSystem.EquipStartingGear(targetUid, (IEquipmentLoadout)startingGear, raiseEvent: true, placement: placement);

        if (_invSystem.TryGetSlotEntity(targetUid, "id", out var idUid) &&
            _idCardSystem.TryGetIdCard(idUid.Value, out var idCardEntity))
        {
            _idCardSystem.TryChangeFullName(idCardEntity, Name(targetUid), idCardEntity.Comp);
        }
    }
}
