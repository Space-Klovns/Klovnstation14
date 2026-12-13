using Content.Shared.Hands.EntitySystems;
using Content.Shared.Roles;

namespace Content.Shared._KS14.Accessories;

// Accessories handed out by starting gear and loadouts.
public abstract partial class KsSharedAccessorySystem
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
            if (TryGetWornHolder(mob, out var holder) && TryAttach(null, holder.Value.AsNullable(), accessory))
                continue;

            EnsureComp<KsPendingAccessoriesComponent>(mob).Accessories.Add(accessory);
        }
    }

    [SubscribeLocalEvent]
    private void OnStartingGearEquipped(Entity<KsPendingAccessoriesComponent> entity, ref StartingGearEquippedEvent args)
    {
        RemCompDeferred<KsPendingAccessoriesComponent>(entity);

        foreach (var accessory in entity.Comp.Accessories)
        {
            if (TerminatingOrDeleted(accessory))
                continue;

            if (TryGetWornHolder(entity, out var holder) && TryAttach(null, holder.Value.AsNullable(), accessory))
                continue;

            _handsSystem.PickupOrDrop(entity, accessory);
        }
    }
}
