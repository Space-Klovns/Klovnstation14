using Content.Shared.Buckle;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Standing;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Heals bodies that stand on carpet.
/// </summary>
public sealed partial class KsFloodCarpetHealingSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private KsFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        var query = EntityQueryEnumerator<KsFloodCarpetHealingComponent>();
        while (query.MoveNext(out var uid, out var healingComponent))
        {
            if (!EntityManager.IsQueuedForDeletion(uid) && _mobStateSystem.IsAlive(uid))
                TryHeal((uid, healingComponent));
        }
    }

    private void TryHeal(Entity<KsFloodCarpetHealingComponent> entity)
    {
        if (_gameTiming.CurTime < entity.Comp.NextHeal || _containerSystem.IsEntityOrParentInContainer(entity.Owner))
            return;

        entity.Comp.NextHeal = _gameTiming.CurTime + entity.Comp.HealInterval;
        if (!_buckleSystem.IsBuckled(entity.Owner) && !_standingStateSystem.IsDown(entity.Owner) &&
            _carpetSystem.IsOnCarpet(entity))
            _damageableSystem.HealEvenly(entity.Owner, -entity.Comp.CarpetHealing);
    }
}
