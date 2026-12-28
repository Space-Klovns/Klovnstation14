using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Execution;

/// <summary>
/// Handles the GunExecutedEvent for cartridge-based ammunition.
/// Populates the damage specifier and marks the cartridge as spent.
/// </summary>
public sealed partial class CartridgeExecutionSystem : EntitySystem
{
    [Dependency] private IComponentFactory _componentFactory = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;

    [SubscribeLocalEvent]
    private void OnCartridgeExecuted(EntityUid uid, CartridgeAmmoComponent component, ref GunExecutedEvent args)
    {
        if (component.Spent)
        {
            args.Cancelled = true;
            return;
        }

        if (ProtoMan.TryIndex(component.Prototype, out EntityPrototype? proto) &&
            proto.TryGetComponent<ProjectileComponent>(out var projectile, _componentFactory))
        {
            args.Damage = projectile.Damage;
        }
    }

    [SubscribeLocalEvent]
    private void OnCartridgeFinishedExecution(Entity<CartridgeAmmoComponent> entity, ref GunFinishedExecutionEvent args)
    {
        entity.Comp.Spent = true;
        _appearanceSystem.SetData(entity.Owner, AmmoVisuals.Spent, true);
        Dirty(entity);

        // A caseless round leaves nothing behind, as when it is fired.
        if (entity.Comp.DeleteOnSpawn)
            PredictedQueueDel(entity.Owner);
    }
}
