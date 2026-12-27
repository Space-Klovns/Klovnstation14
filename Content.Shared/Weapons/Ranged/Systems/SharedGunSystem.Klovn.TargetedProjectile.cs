using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.Weapons.Ranged.Systems;

// Partial: the networked state of a targeted projectile. A shot outlives its target easily, and the generated state
//      logs an error for every player sent one whose target is gone.
public abstract partial class SharedGunSystem
{
    [SubscribeLocalEvent]
    private void OnTargetedProjectileGetState(Entity<TargetedProjectileComponent> entity, ref ComponentGetState args)
    {
        // Quiet on a deleted target, which is sent as none.
        TryGetNetEntity(entity.Comp.Target, out var targetNetEntity);
        args.State = new KsTargetedProjectileComponentState(targetNetEntity);
    }

    [SubscribeLocalEvent]
    private void OnTargetedProjectileHandleState(Entity<TargetedProjectileComponent> entity, ref ComponentHandleState args)
    {
        if (args.Current is not KsTargetedProjectileComponentState state)
            return;

        entity.Comp.Target = EnsureEntity<TargetedProjectileComponent>(state.Target, entity.Owner) ?? EntityUid.Invalid;
    }
}

[Serializable, NetSerializable]
public sealed class KsTargetedProjectileComponentState(NetEntity? target) : ComponentState
{
    public readonly NetEntity? Target = target;
}
