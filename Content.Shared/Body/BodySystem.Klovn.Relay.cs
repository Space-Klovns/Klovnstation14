using Content.Shared.Inventory.Events;
using Content.Shared.Mech.EntitySystems;
using Content.Shared.Rejuvenate;
using Content.Shared.Weapons.Melee;

namespace Content.Shared.Body;

// Relays the body owns, for events upstream doesn't relay to organs. One subscription per component and event pair:
// another system that needs one of these on a body subscribes to the relayed form on its organ.
public sealed partial class BodySystem
{
    // Organs empty their solutions on it (MetabolizerSystem.Klovn.Rejuvenate.cs).
    [SubscribeLocalEvent]
    private void OnKsRejuvenate(Entity<BodyComponent> entity, ref RejuvenateEvent args)
    {
        RelayEvent(entity, args);
    }

    // An organ can be the weapon its hand attacks with (KsOrganMeleeWeaponSystem). After a mech's, which a pilot
    // attacks with instead.
    [SubscribeLocalEvent(after: [typeof(SharedMechSystem)])]
    private void OnKsGetMeleeWeapon(Entity<BodyComponent> entity, ref GetMeleeWeaponEvent args)
    {
        if (!args.Handled)
            RelayEvent(entity, args);
    }

    // An organ can leave nothing to wear something on (KsOrganSlotBlockSystem).
    [SubscribeLocalEvent]
    private void OnKsEquipTargetAttempt(Entity<BodyComponent> entity, ref IsEquippingTargetAttemptEvent args)
    {
        if (!args.Cancelled)
            RelayEvent(entity, args);
    }
}
