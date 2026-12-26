using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;

namespace Content.Server._KS14.NPC.Queries.Considerations;

/// <summary>
/// Passes the entity set under <see cref="PreferredTargetKey"/>, and every entity while none is set. Give its
/// curve a low score above 0, so that other candidates are disfavoured rather than ruled out. One within
/// <see cref="NearRange"/> of the owner passes too, unless the preferred entity is one it was ordered to attack.
/// </summary>
public sealed partial class KsPreferredTargetCon : UtilityConsideration
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    /// The blackboard key that holds the preferred entity.
    /// </summary>
    public const string PreferredTargetKey = "KsPreferredTarget";

    /// <summary>
    /// How near the owner any candidate is as good as the preferred one. 0 for none.
    /// </summary>
    [DataField]
    public float NearRange;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
    {
        if (!blackboard.TryGetValue<EntityUid>(PreferredTargetKey, out var preferredUid, _entityManager) ||
            !preferredUid.IsValid() || preferredUid == targetUid)
            return 1f;

        if (NearRange <= 0f ||
            blackboard.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out var orderedUid, _entityManager) &&
            orderedUid == preferredUid)
            return 0f;

        return _transformSystem.InRange(ownerUid, targetUid, NearRange) ? 1f : 0f;
    }
}
