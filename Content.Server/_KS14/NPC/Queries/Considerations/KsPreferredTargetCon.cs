using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;

namespace Content.Server._KS14.NPC.Queries.Considerations;

/// <summary>
/// Passes the entity set under <see cref="PreferredTargetKey"/>, and every entity while none is set. Give its
/// curve a low score above 0, so that other candidates are disfavoured rather than ruled out.
/// </summary>
public sealed partial class KsPreferredTargetCon : UtilityConsideration
{
    [Dependency] private IEntityManager _entityManager = default!;

    /// <summary>
    /// The blackboard key that holds the preferred entity.
    /// </summary>
    public const string PreferredTargetKey = "KsPreferredTarget";

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
        => !blackboard.TryGetValue<EntityUid>(PreferredTargetKey, out var preferredUid, _entityManager) ||
           !preferredUid.IsValid() || preferredUid == targetUid
            ? 1f
            : 0f;
}
