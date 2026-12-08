using Content.Shared.Construction;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Construction.Completions;

/// <summary>
///     Heals up to <see cref="Amount"/> of the entity's damage in <see cref="Group"/>, spread over the group's types by
///     how much of each there is.
/// </summary>
[DataDefinition]
public sealed partial class KsHealDamageGroup : IGraphAction
{
    [Dependency] private DamageableSystem _damageableSystem = default!;

    [DataField(required: true)]
    public ProtoId<DamageGroupPrototype> Group;

    /// <summary>
    ///     How much to heal. Positive.
    /// </summary>
    [DataField(required: true)]
    public FixedPoint2 Amount;

    public void PerformAction(EntityUid uid, EntityUid? userUid, IEntityManager entityManager)
    {
        _damageableSystem.HealDistributed(uid, -Amount, Group, userUid);
    }
}
