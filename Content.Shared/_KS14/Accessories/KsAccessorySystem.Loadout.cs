using Content.Shared.Roles;

namespace Content.Shared._KS14.Accessories;

// Accessories handed out by starting gear and loadouts.
public sealed partial class KsAccessorySystem
{
    /// <summary>
    ///     Spawns the accessories of some starting gear and attaches them to the jumpsuit the mob wears, or keeps
    ///     them until the gear is complete if it has none yet.
    /// </summary>
    public void SpawnStartingAccessories(EntityUid mob, IEquipmentLoadout? startingGear)
    {
        if (startingGear is not IKsAccessoryLoadout { KsAccessories.Count: > 0 } loadout)
            return;

        var coordinates = Transform(mob).Coordinates;
        foreach (var accessoryProto in loadout.KsAccessories)
        {
            var accessory = Spawn(accessoryProto, coordinates);
            if (TryGetWornHolder(mob, out var holder) && TryAttach(null, holder.AsNullable(), accessory))
                continue;

            EnsureComp<KsPendingAccessoriesComponent>(mob).Accessories.Add(accessory);
        }
    }

    [SubscribeLocalEvent]
    private void OnStartingGearEquipped(Entity<KsPendingAccessoriesComponent> entity, ref StartingGearEquippedEvent args)
    {
        // Not deferred: a second batch in the same tick must start a fresh component.
        var accessories = new List<EntityUid>(entity.Comp.Accessories);
        RemComp<KsPendingAccessoriesComponent>(entity);

        foreach (var accessory in accessories)
        {
            if (TerminatingOrDeleted(accessory))
                continue;

            if (TryGetWornHolder(entity, out var holder) && TryAttach(null, holder.AsNullable(), accessory))
                continue;

            _handsSystem.PickupOrDrop(entity, accessory);
            if (args.KsPlacement is { } placement)
                (_handsSystem.IsHolding(entity.Owner, accessory) ? placement.Unattached : placement.Unplaced).Add(accessory);
        }
    }
}
