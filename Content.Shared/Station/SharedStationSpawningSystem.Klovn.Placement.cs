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
    ///     Notes the gear that the mob has no slot or hands for, which is never spawned.
    /// </summary>
    private void KsCollectMissing(EntityUid entity, IEquipmentLoadout startingGear, KsGearPlacement? placement)
    {
        if (placement == null)
            return;

        foreach (var (slotName, equipmentId) in startingGear.Equipment)
        {
            if (!string.IsNullOrEmpty(equipmentId) && !InventorySystem.HasSlot(entity, slotName))
                placement.Missing.Add(equipmentId);
        }

        if (!_handsQuery.HasComp(entity))
            placement.Missing.AddRange(startingGear.Inhand);
    }

    /// <summary>
    ///     Spawns the contents meant for a worn item that isn't a storage: into its item slots if it has them.
    ///     With nothing to hold them they are left at the mob's feet. Only for a caller that asked to be told:
    ///     a round-start spawn skips such contents.
    /// </summary>
    private void KsFillWithoutStorage(EntityUid entity, string slotName, List<EntProtoId> contents, KsGearPlacement? placement)
    {
        if (placement == null)
            return;

        ItemSlotsComponent? itemSlotsComponent = null;
        if (InventorySystem.TryGetSlotEntity(entity, slotName, out var containerUid))
            TryComp(containerUid, out itemSlotsComponent);

        var coordinates = _xformSystem.GetMapCoordinates(entity);
        foreach (var content in contents)
        {
            var itemUid = Spawn(content, coordinates);
            if (itemSlotsComponent != null &&
                _itemSlotsSystem.TryInsertEmpty((containerUid!.Value, itemSlotsComponent), itemUid, user: null, excludeUserAudio: true))
            {
                continue;
            }

            placement.Unplaced.Add(itemUid);
        }
    }
}
