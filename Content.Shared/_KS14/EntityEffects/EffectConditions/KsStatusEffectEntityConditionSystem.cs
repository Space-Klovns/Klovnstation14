using Content.Shared.EntityConditions;
using Content.Shared.Localizations;
using Content.Shared.StatusEffectNew;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.EntityEffects.EffectConditions;

/// <summary>
///     Returns true if the entity has a status effect. Paired with a short status effect an effect adds, inverted, it
///         limits that effect to once per the status effect's length.
/// </summary>
/// <inheritdoc cref="EntityConditionSystem{T, TCondition}"/>
public sealed partial class KsStatusEffectEntityConditionSystem : EntityConditionSystem<MetaDataComponent, KsStatusEffectCondition>
{
    [Dependency] private StatusEffectsSystem _statusEffectsSystem = default!;

    protected override void Condition(Entity<MetaDataComponent> entity, ref EntityConditionEvent<KsStatusEffectCondition> args)
    {
        args.Result = _statusEffectsSystem.HasStatusEffect(entity.Owner, args.Condition.EffectProto);
    }
}

/// <inheritdoc cref="EntityCondition"/>
public sealed partial class KsStatusEffectCondition : EntityConditionBase<KsStatusEffectCondition>
{
    [DataField(required: true)]
    public EntProtoId EffectProto;

    public override string EntityConditionGuidebookText(IPrototypeManager prototype) =>
        Loc.GetString("ks-entity-condition-guidebook-status-effect",
            ("effect", IoCManager.Resolve<ContentLocalizationManager>().GetLocalizedPrototypeName(prototype.Index(EffectProto))),
            ("inverted", Inverted));
}
