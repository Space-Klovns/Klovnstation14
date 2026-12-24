using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Infection;
using Content.Server._KS14.Flood.Npc.Coordination;
using Content.Server._KS14.Flood.Swarm;
using Content.Server._KS14.NPC.Utility;
using Content.Server.NPC.Systems;
using Content.Shared.Mobs.Components;
using Content.Shared._KS14.Flood.Infection;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// Has autonomous infectors use whatever is in reach: a fallen combat form, a corpse, or another swarm.
/// Controlled infectors choose their own victim.
/// </summary>
public sealed partial class KsFloodInfectorSeekSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;
    [Dependency] private KsFloodConversionSystem _conversionSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodInfectorSystem _infectorSystem = default!;
    [Dependency] private KsFloodSwarmSystem _swarmSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private IRobustRandom _random = default!;

    private readonly HashSet<Entity<MobStateComponent>> _corpseCandidates = new();

    // Infectors released together should not all look around on the same tick.
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodInfectorSeekComponent> entity, ref MapInitEvent args)
        => entity.Comp.NextSeek = NpcThrottle.Spread(_gameTiming.CurTime, entity.Comp.Interval, _random);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsFloodInfectorSeekComponent, KsFloodInfectorComponent>();
        while (query.MoveNext(out var uid, out var seekComponent, out var infectorComponent))
        {
            if (NpcThrottle.TryConsume(ref seekComponent.NextSeek, _gameTiming.CurTime, seekComponent.Interval) &&
                infectorComponent.Host == null)
                SeekHost((uid, infectorComponent), seekComponent);
        }
    }

    private void SeekHost(Entity<KsFloodInfectorComponent> entity, KsFloodInfectorSeekComponent seekComponent)
    {
        if (_gameTiming.CurTime < entity.Comp.NextBite || !_formSystem.CanAct(entity) ||
            !_formSystem.IsAutonomous(entity))
            return;

        if (_infectorSystem.TryReanimate(entity))
            return;

        // Its planner attacks a living enemy in reach, which comes before any corpse.
        if (!HasEnemyInReach(entity, seekComponent) && TryLatchCorpse(entity))
            return;

        _swarmSystem.TryMerge(entity.Owner);
    }

    private bool HasEnemyInReach(EntityUid uid, KsFloodInfectorSeekComponent seekComponent)
        => _npcSystem.TryGetNpc(uid, out var npcComponent) &&
           npcComponent.Blackboard.TryGetValue<float>(seekComponent.EnemyReachKey, out var reach, EntityManager) &&
           _coordinationSystem.HasReachableThreat(uid, reach);

    private bool TryLatchCorpse(Entity<KsFloodInfectorComponent> entity)
    {
        // Pursue the hive assignment before trying any other nearby corpse.
        if (_coordinationSystem.TryGetAssignedCorpse(entity, out var assignedUid) &&
            _coordinationSystem.CanSeekCorpseFor(entity, assignedUid))
        {
            TryLatchWithRoom(entity, assignedUid);
            return true;
        }

        // Hostile HTN targets living mobs. Seek unclaimed corpses separately.
        _corpseCandidates.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(entity).Coordinates, entity.Comp.LatchRange, _corpseCandidates);
        foreach (var (corpseUid, _) in _corpseCandidates)
        {
            if (_coordinationSystem.CanSeekCorpseFor(entity, corpseUid) && TryLatchWithRoom(entity, corpseUid))
                return true;
        }

        return false;
    }

    // Seeking goes by the room the hive had at its last pass, which another infector may have taken since.
    private bool TryLatchWithRoom(Entity<KsFloodInfectorComponent> entity, EntityUid corpseUid)
        => _conversionSystem.CanConvert(corpseUid) && _infectorSystem.TryLatch(entity, corpseUid);
}
