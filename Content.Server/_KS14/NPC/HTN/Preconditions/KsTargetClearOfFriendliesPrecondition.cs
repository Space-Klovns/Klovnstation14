using Content.Server.NPC;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;

namespace Content.Server._KS14.NPC.HTN.Preconditions;

/// <summary>
///     Met while no more than <see cref="Maximum"/> living friendlies are near the target, the owner aside: somewhere to
///         send a grenade. Goes by faction; <c>ContactClearOfSquadCon</c> is the one for squads.
/// </summary>
public sealed partial class KsTargetClearOfFriendliesPrecondition : KsInvertiblePrecondition
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [DataField]
    public string TargetKey = "Target";

    /// <summary>
    ///     Blackboard key holding how near the target counts.
    /// </summary>
    [DataField(required: true)]
    public string RangeKey = default!;

    [DataField]
    public int Maximum;

    private readonly HashSet<Entity<MobStateComponent>> _nearbyMobs = new();

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var targetUid, _entityManager))
            return false;

        var ownerUid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        _nearbyMobs.Clear();
        _entityLookupSystem.GetEntitiesInRange(_transformSystem.GetMapCoordinates(targetUid),
            blackboard.GetValueOrDefault<float>(RangeKey, _entityManager), _nearbyMobs);

        var friendlies = 0;
        foreach (var mob in _nearbyMobs)
        {
            if (mob.Owner != ownerUid && mob.Owner != targetUid && _mobStateSystem.IsAlive(mob.Owner, mob.Comp) &&
                _npcFactionSystem.IsEntityFriendly(ownerUid, mob.Owner) && ++friendlies > Maximum)
                return false;
        }

        return true;
    }
}
