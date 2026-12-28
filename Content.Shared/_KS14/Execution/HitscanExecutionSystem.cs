using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared._KS14.Execution;

/// <summary>
/// Handles the GunExecutedEvent for hitscan ammunition. Whatever provides it spawns the shot, and has been charged for it.
/// </summary>
public sealed partial class HitscanExecutionSystem : EntitySystem
{
    [Dependency] private EntityQuery<HitscanBasicDamageComponent> _damageQuery = default!;

    [SubscribeLocalEvent]
    private void OnHitscanExecuted(Entity<HitscanAmmoComponent> entity, ref GunExecutedEvent args)
    {
        if (_damageQuery.TryComp(entity, out var damageComponent))
            args.Damage = damageComponent.Damage;

        // It is never fired, which is what would have deleted it. At once, as with projectiles.
        Del(entity.Owner);
    }
}
