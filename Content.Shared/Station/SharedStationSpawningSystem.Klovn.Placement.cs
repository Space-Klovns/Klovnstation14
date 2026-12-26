using Content.Shared._KS14.Station;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared.Station;

// Starting gear for callers that need to know where each item went.
public abstract partial class SharedStationSpawningSystem
{
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;

    /// <summary>
    ///     Equips a loadout's shared gear and then its own, without raising <see cref="StartingGearEquippedEvent"/>.
    /// </summary>
    private void KsEquipLoadout(EntityUid entity, LoadoutPrototype loadout, KsGearPlacement? placement)
    {
        ProtoMan.Resolve(loadout.StartingGear, out var startingGear);
        EquipStartingGear(entity, (IEquipmentLoadout?)startingGear, raiseEvent: false, placement: placement);
        EquipStartingGear(entity, (IEquipmentLoadout)loadout, raiseEvent: false, placement: placement);
    }

    /// <summary>
    ///     Spawns the contents meant for a worn item that isn't a storage: into its item slots if it has them.
    ///     With nothing to hold them they are left at the mob's feet, but only for a caller that asked to be told:
    ///     a round-start spawn skips the contents of a bag that wasn't picked.
    /// </summary>
    private void KsFillWithoutStorage(EntityUid entity, string slotName, List<EntProtoId> contents, KsGearPlacement? placement)
    {
        ItemSlotsComponent? itemSlotsComponent = null;
        if (InventorySystem.TryGetSlotEntity(entity, slotName, out var containerUid))
            TryComp(containerUid, out itemSlotsComponent);

        if (itemSlotsComponent == null && placement == null)
            return;

        var coordinates = _xformSystem.GetMapCoordinates(entity);
        foreach (var content in contents)
        {
            var itemUid = Spawn(content, coordinates);
            if (itemSlotsComponent != null &&
                _itemSlotsSystem.TryInsertEmpty((containerUid!.Value, itemSlotsComponent), itemUid, user: null, excludeUserAudio: true))
            {
                continue;
            }

            placement?.Unplaced.Add(itemUid);
        }
    }
}
