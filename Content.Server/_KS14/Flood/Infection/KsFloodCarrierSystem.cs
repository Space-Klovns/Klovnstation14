using Content.Server._KS14.Flood.Forms;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.ActionBlocker;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Ruptures carriers.
/// </summary>
public sealed partial class KsFloodCarrierSystem : KsSharedFloodCarrierSystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsFloodReleaseSystem _releaseSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;

    private const string TargetKey = "Target";
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        var query = EntityQueryEnumerator<KsFloodCarrierComponent>();
        while (query.MoveNext(out var uid, out var carrierComponent))
        {
            Entity<KsFloodCarrierComponent> carrier = (uid, carrierComponent);
            if (_formSystem.IsActive(uid) && _formSystem.IsAutonomous(uid) && IsTargetInReach(carrier) &&
                _actionBlockerSystem.CanInteract(uid, null))
                Rupture(carrier);
        }
    }

    // By-value class events cannot use Entity<T> handlers (RA0054).
    [SubscribeLocalEvent]
    private void OnMeleeHit(EntityUid uid, KsFloodCarrierComponent component, MeleeHitEvent args)
    {
        if (!args.IsHit || args.Handled || args.User != uid || args.HitEntities.Count == 0 ||
            !_mobStateSystem.IsAlive(uid) || EntityManager.IsQueuedForDeletion(uid))
            return;

        args.Handled = true;
        Rupture((uid, component));
    }

    [SubscribeLocalEvent]
    private void OnMobStateChanged(EntityUid uid, KsFloodCarrierComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            Rupture((uid, component));
    }

    protected override void Rupture(Entity<KsFloodCarrierComponent> entity)
    {
        if (EntityManager.IsQueuedForDeletion(entity))
            return;

        _releaseSystem.ReleaseSpores(entity.Owner);
        var count = entity.Comp.Infectors.Next(_random);
        if (_mindSystem.TryGetMind(entity, out var mindId, out var mindComponent))
        {
            // Preserve the player even if no more autonomous infectors are allowed.
            var infectorUid = SpawnAtPosition(KsFloodReleaseSystem.InfectorPrototype, Transform(entity).Coordinates);
            _mindSystem.TransferTo(mindId, infectorUid, mind: mindComponent);
            count--;
        }

        _releaseSystem.ReleaseInfectors(entity, count, scatterRadius: entity.Comp.ScatterRadius);
        QueueDel(entity);
    }

    private bool IsTargetInReach(Entity<KsFloodCarrierComponent> entity)
    {
        return _npcSystem.TryGetNpc(entity, out var npcComponent) &&
               npcComponent.Blackboard.TryGetValue<EntityUid>(TargetKey, out var targetUid, EntityManager) &&
               !TerminatingOrDeleted(targetUid) && !_formQuery.HasComp(targetUid) &&
               _mobStateSystem.IsAlive(targetUid) &&
               _interactionSystem.InRangeUnobstructed(entity.Owner, targetUid, entity.Comp.AutoRuptureRange);
    }
}
