using Content.Shared.Construction;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Construction.Conditions;

/// <summary>
///     Whether the entity has more than <see cref="Threshold"/> damage in <see cref="Group"/>.
/// </summary>
[DataDefinition]
public sealed partial class KsHasDamageGroup : IGraphCondition
{
    [Dependency] private DamageableSystem _damageableSystem = default!;

    [DataField(required: true)]
    public ProtoId<DamageGroupPrototype> Group;

    /// <summary>
    ///     The group's damage must be above this.
    /// </summary>
    [DataField]
    public FixedPoint2 Threshold = FixedPoint2.Zero;

    public bool Condition(EntityUid uid, IEntityManager entityManager)
    {
        if (!entityManager.TryGetComponent<DamageableComponent>(uid, out var damageableComponent))
            return false;

        return _damageableSystem.GetPositiveDamage((uid, damageableComponent), Group).GetTotal() > Threshold;
    }

    public bool DoExamine(ExaminedEvent args) => false;

    private static readonly IEnumerable<ConstructionGuideEntry> EmptyGuideEntry = [];
    public IEnumerable<ConstructionGuideEntry> GenerateGuideEntry() => EmptyGuideEntry;
}
