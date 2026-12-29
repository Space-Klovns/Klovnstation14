using Content.Shared.Body;
using Content.Shared.Damage.Components;
using Content.Shared.Rejuvenate;

namespace Content.Shared.Damage.Systems;

public sealed partial class DamageableSystem
{
    // Rejuvenating a body heals the organs in it too (BodySystem.Klovn.Relay.cs).
    [SubscribeLocalEvent]
    private void OnKsBodyRejuvenate(Entity<DamageableComponent> entity, ref BodyRelayedEvent<RejuvenateEvent> args)
    {
        ClearAllDamage(entity.AsNullable());
    }
}
