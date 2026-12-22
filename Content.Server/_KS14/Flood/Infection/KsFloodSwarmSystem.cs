using Content.Server._KS14.Flood.Forms;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Merges infectors into swarms, and takes members off a swarm as it is wounded.
/// </summary>
public sealed partial class KsFloodSwarmSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFloodInfectorSystem _infectorSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private MobThresholdSystem _mobThresholdSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<KsFloodInfectorComponent> _infectorQuery = default!;
    [Dependency] private EntityQuery<KsFloodSwarmComponent> _swarmQuery = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private readonly HashSet<Entity<KsFloodSwarmComponent>> _nearbySwarms = new();
    private TimeSpan _nextUpdate;

    public override void Initialize()
    {
        base.Initialize();

        // A swarm loses its dead members before it does anything else.
        UpdatesBefore.Add(typeof(KsFloodInfectorSystem));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        var query = EntityQueryEnumerator<KsFloodSwarmComponent>();
        while (query.MoveNext(out var uid, out var swarmComponent))
        {
            if (_mobStateSystem.IsAlive(uid) && !EntityManager.IsQueuedForDeletion(uid))
                Trim((uid, swarmComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodSwarmComponent> entity, ref MapInitEvent args)
    {
        entity.Comp.NextMerge = _gameTiming.CurTime + entity.Comp.MergeInterval;
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFloodSwarmComponent> entity, ref ExaminedEvent args)
    {
        if (entity.Comp.Members <= 1)
            return;

        // One above State, so that the count comes before what the infector is doing.
        using (args.PushKsGroup(nameof(KsFloodSwarmComponent), KsExaminePriority.State + 1))
            args.PushMarkup(Loc.GetString("ks-flood-swarm-count", ("count", entity.Comp.Members)));
    }

    /// <summary>
    /// How many forms an entity counts as.
    /// </summary>
    public int GetMembers(EntityUid uid)
        => _swarmQuery.CompOrNull(uid)?.Members ?? 1;

    /// <summary>
    /// Leaves behind what remains of a dead member.
    /// </summary>
    public void SpawnRemains(Entity<KsFloodSwarmComponent?> entity)
    {
        if (_swarmQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            SpawnAtPosition(entity.Comp.Remains, Transform(entity).Coordinates);
    }

    /// <summary>
    /// Removes one healthy member, leaving no remains. Returns false, changing nothing, if there is no other member
    /// to carry on.
    /// </summary>
    public bool TrySpendMember(Entity<KsFloodSwarmComponent?> entity)
    {
        if (!_swarmQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) || entity.Comp.Members <= 1)
            return false;

        // The wounds stay. Trim keeps them below one member's health, so they cannot kill the rest.
        var perMember = _mobThresholdSystem.GetThresholdForState(entity, MobState.Dead) / (float)entity.Comp.Members;
        entity.Comp.Members--;
        _mobThresholdSystem.SetMobStateThreshold(entity, perMember * entity.Comp.Members, MobState.Dead);
        UpdateAppearance((entity.Owner, entity.Comp));
        return true;
    }

    /// <summary>
    /// Takes in one other swarm nearby, if both are free to merge.
    /// </summary>
    public bool TryMerge(Entity<KsFloodSwarmComponent?> entity)
    {
        if (!_swarmQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return false;

        Entity<KsFloodSwarmComponent> swarm = (entity.Owner, entity.Comp);
        if (!CanMerge(swarm))
            return false;

        swarm.Comp.NextMerge = _gameTiming.CurTime + swarm.Comp.MergeInterval;
        _nearbySwarms.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(swarm).Coordinates, swarm.Comp.MergeRange, _nearbySwarms);
        foreach (var other in _nearbySwarms)
        {
            if (other.Owner == swarm.Owner || swarm.Comp.Members + other.Comp.Members > swarm.Comp.MaxMembers ||
                !CanMerge(other) ||
                !_interactionSystem.InRangeUnobstructed(swarm.Owner, other.Owner, swarm.Comp.MergeRange))
                continue;

            Merge(swarm, other);
            return true;
        }

        return false;
    }

    private bool CanMerge(Entity<KsFloodSwarmComponent> entity)
    {
        return entity.Comp.Members < entity.Comp.MaxMembers && entity.Comp.NextMerge <= _gameTiming.CurTime &&
               _infectorQuery.TryComp(entity, out var infectorComponent) && infectorComponent.Host == null &&
               infectorComponent.NextBite <= _gameTiming.CurTime && _formSystem.IsAutonomous(entity) &&
               _infectorSystem.CanAct(entity);
    }

    private void Merge(Entity<KsFloodSwarmComponent> entity, Entity<KsFloodSwarmComponent> other)
    {
        // Pool the remaining health, not just the maximum. Merging two wounded groups must not heal them or reset
        // their damage.
        var maximum = _mobThresholdSystem.GetThresholdForState(entity, MobState.Dead) +
                      _mobThresholdSystem.GetThresholdForState(other, MobState.Dead);
        var wounds = _damageableSystem.GetPositiveDamage((entity.Owner, _damageableQuery.Comp(entity))) +
                     _damageableSystem.GetPositiveDamage((other.Owner, _damageableQuery.Comp(other)));
        entity.Comp.Members += other.Comp.Members;
        QueueDel(other);
        _mobThresholdSystem.SetMobStateThreshold(entity, maximum, MobState.Dead);
        _damageableSystem.SetDamage(entity.Owner, wounds);
        Trim(entity);
        UpdateAppearance(entity);
    }

    /// <summary>
    /// Removes as many members as the swarm's wounds would have killed, wounds included.
    /// </summary>
    private void Trim(Entity<KsFloodSwarmComponent> entity)
    {
        if (entity.Comp.Members <= 1)
            return;

        var maximum = _mobThresholdSystem.GetThresholdForState(entity, MobState.Dead);
        var perMember = maximum / (float)entity.Comp.Members;
        var wounds = _damageableSystem.GetPositiveDamage((entity.Owner, _damageableQuery.Comp(entity))).GetTotal();
        if (perMember <= 0 || wounds < perMember || wounds >= maximum)
            return;

        var lost = Math.Min(entity.Comp.Members - 1, (wounds / perMember).Int());
        entity.Comp.Members -= lost;
        // Remove the lost members' wounds before reducing the death threshold so the survivors never briefly enter
        // the dead state.
        _damageableSystem.HealEvenly(entity.Owner, -(perMember * lost));
        _mobThresholdSystem.SetMobStateThreshold(entity, perMember * entity.Comp.Members, MobState.Dead);
        UpdateAppearance(entity);
        SpawnRemains(entity.AsNullable());
    }

    private void UpdateAppearance(Entity<KsFloodSwarmComponent> entity)
    {
        _appearanceSystem.SetData(entity, KsFloodSwarmVisuals.Second, entity.Comp.Members >= 2);
        _appearanceSystem.SetData(entity, KsFloodSwarmVisuals.Third, entity.Comp.Members >= 3);
        _appearanceSystem.SetData(entity, KsFloodSwarmVisuals.Fourth, entity.Comp.Members >= 4);
    }
}
