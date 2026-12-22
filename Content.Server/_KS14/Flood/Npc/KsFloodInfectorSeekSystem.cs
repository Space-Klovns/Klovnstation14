using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Infection;
using Content.Server._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc;

/// <summary>
/// Has autonomous infectors use whatever is in reach: a fallen combat form, a corpse, or another swarm.
/// Controlled infectors choose their own victim.
/// </summary>
public sealed partial class KsFloodInfectorSeekSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodInfectorSystem _infectorSystem = default!;
    [Dependency] private KsFloodSwarmSystem _swarmSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;

    private readonly HashSet<Entity<MobStateComponent>> _corpseCandidates = new();

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        var query = EntityQueryEnumerator<KsFloodInfectorComponent>();
        while (query.MoveNext(out var uid, out var infectorComponent))
        {
            if (infectorComponent.Host == null && !EntityManager.IsQueuedForDeletion(uid) && _mobStateSystem.IsAlive(uid))
                SeekHost((uid, infectorComponent));
        }
    }

    private void SeekHost(Entity<KsFloodInfectorComponent> entity)
    {
        if (_gameTiming.CurTime < entity.Comp.NextBite || !_formSystem.CanAct(entity) ||
            !_formSystem.IsAutonomous(entity))
            return;

        if (_infectorSystem.TryReanimate(entity))
            return;

        // Pursue the hive assignment before trying any other nearby corpse.
        if (_coordinationSystem.TryGetAssignedCorpse(entity, out var assignedUid) &&
            _coordinationSystem.CanSeekCorpseFor(entity, assignedUid))
        {
            _infectorSystem.TryLatch(entity, assignedUid);
            return;
        }

        // Hostile HTN targets living mobs. Seek unclaimed corpses separately.
        _corpseCandidates.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(entity).Coordinates, entity.Comp.CorpseSearchRange, _corpseCandidates);
        foreach (var (corpseUid, _) in _corpseCandidates)
        {
            if (_coordinationSystem.CanSeekCorpseFor(entity, corpseUid) && _infectorSystem.TryLatch(entity, corpseUid))
                return;
        }

        _swarmSystem.TryMerge(entity.Owner);
    }
}
