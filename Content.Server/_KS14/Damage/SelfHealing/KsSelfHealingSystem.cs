using Content.Shared._KS14.Damage.SelfHealing;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Damage.SelfHealing;

/// <summary>
///     Heals what has a <see cref="KsSelfHealingComponent"/>, once a second while it is hurt.
/// </summary>
/// <remarks>
///     The server's alone: clients get the damage as it changes.
/// </remarks>
public sealed partial class KsSelfHealingSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;

    private static readonly TimeSpan HealInterval = TimeSpan.FromSeconds(1);

    // Not an Entity<T>, as the event is raised by value.
    [SubscribeLocalEvent]
    private void OnDamageChanged(EntityUid uid, KsSelfHealingComponent component, DamageChangedEvent args)
    {
        UpdateActive((uid, args.Damageable));
    }

    // Something can start out hurt, or be given this while it is.
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsSelfHealingComponent> entity, ref MapInitEvent args)
    {
        if (TryComp<DamageableComponent>(entity, out var damageableComponent))
            UpdateActive((entity, damageableComponent));
    }

    private void UpdateActive(Entity<DamageableComponent> entity)
    {
        var uid = entity.Owner;
        if (_damageableSystem.GetPositiveDamage(entity).Empty)
        {
            RemCompDeferred<KsActiveSelfHealingComponent>(uid);
            return;
        }

        // One that healed fully this tick is still stored, but shut down.
        if (TryComp<KsActiveSelfHealingComponent>(uid, out var activeComponent) && activeComponent.LifeStage <= ComponentLifeStage.Running)
            return;

        activeComponent = EnsureComp<KsActiveSelfHealingComponent>(uid);
        activeComponent.NextHeal = _gameTiming.CurTime + HealInterval;
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsSelfHealingComponent> entity, ref ComponentShutdown args)
    {
        RemCompDeferred<KsActiveSelfHealingComponent>(entity);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var currentTime = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<KsActiveSelfHealingComponent, KsSelfHealingComponent, DamageableComponent>();
        while (query.MoveNext(out var uid, out var activeComponent, out var selfHealingComponent, out var damageableComponent))
        {
            if (activeComponent.LifeStage > ComponentLifeStage.Running || activeComponent.NextHeal > currentTime)
                continue;

            activeComponent.NextHeal += HealInterval;
            _damageableSystem.HealEvenly((uid, damageableComponent), -selfHealingComponent.HealPerSecond * HealInterval.TotalSeconds);
        }
    }
}
