using Content.Shared._KS14.Station;
using Content.Shared.Access.Systems;
using Content.Shared.Inventory;
using Content.Shared.Roles;

namespace Content.Server.Clothing.Systems;

// Clearing the target before an outfit, and what is done with the outfit once it is on.
public sealed partial class OutfitSystem
{
    [Dependency] private SharedIdCardSystem _idCardSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    ///     Drops everything the target wears at its feet.
    /// </summary>
    private void StripOutfit(Entity<InventoryComponent> target)
    {
        if (!_invSystem.TryGetSlots(target, out var slots))
            return;

        foreach (var slot in slots)
        {
            _invSystem.TryUnequip(target, slot.Name, silent: true, force: true, inventory: target.Comp);
        }
    }

    /// <summary>
    ///     Equips the job's role loadout, if the outfit is a job's, and then the outfit, in the order a spawn does:
    ///     the loadout usually brings the bag that the outfit's items go in.
    /// </summary>
    private void EquipOutfit(EntityUid targetUid, StartingGearPrototype startingGear, KsGearPlacement placement)
    {
        if (TryGetOutfitLoadout(targetUid, startingGear, out var roleLoadout, out var roleLoadoutPrototype))
            _spawningSystem.EquipRoleLoadout(targetUid, roleLoadout, roleLoadoutPrototype, placement: placement);

        _spawningSystem.EquipStartingGear(targetUid, (IEquipmentLoadout)startingGear, raiseEvent: true, placement: placement);

        if (_invSystem.TryGetSlotEntity(targetUid, "id", out var idUid) &&
            _idCardSystem.TryGetIdCard(idUid.Value, out var idCardEntity))
        {
            _idCardSystem.TryChangeFullName(idCardEntity, Name(targetUid), idCardEntity.Comp);
        }
    }
}
