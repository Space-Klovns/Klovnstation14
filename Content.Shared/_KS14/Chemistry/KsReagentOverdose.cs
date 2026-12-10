using Content.Shared.Chemistry.Reagent;
using Content.Shared.EntityConditions.Conditions;
using Content.Shared.EntityEffects;
using Content.Shared.EntityEffects.Effects.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Metabolism;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Chemistry;

/// <summary>
///     Reagents have no overdose field: an overdose is a bloodstream effect that starts hurting once enough of the reagent
///         itself is in the blood. This reads that threshold from the effects, so every reagent's is its own data.
/// </summary>
public static class KsReagentOverdose
{
    public static readonly ProtoId<MetabolismStagePrototype> BloodstreamStage = "Bloodstream";

    /// <summary>
    ///     The lowest amount of this reagent in the blood at which one of its damaging effects starts, or null if none is
    ///         gated on its own amount.
    /// </summary>
    public static FixedPoint2? GetThreshold(ReagentPrototype reagent)
    {
        if (reagent.Metabolisms?.Metabolisms.TryGetValue(BloodstreamStage, out var entry) != true)
            return null;

        FixedPoint2? threshold = null;
        foreach (var effect in entry!.Effects)
        {
            if (!DealsDamage(effect) || effect.Conditions == null)
                continue;

            foreach (var condition in effect.Conditions)
            {
                if (condition is not ReagentCondition reagentCondition
                    || reagentCondition.Reagent != reagent.ID
                    || reagentCondition.Min <= FixedPoint2.Zero)
                    continue;

                if (threshold == null || reagentCondition.Min < threshold)
                    threshold = reagentCondition.Min;
            }
        }

        return threshold;
    }

    public static bool IsOverdosing(ReagentPrototype reagent, FixedPoint2 quantity)
    {
        return GetThreshold(reagent) is { } threshold && quantity >= threshold;
    }

    private static bool DealsDamage(EntityEffect effect)
    {
        switch (effect)
        {
            case HealthChange healthChange:
                return healthChange.Damage.AnyPositive();
            case EvenHealthChange evenHealthChange:
                foreach (var (_, amount) in evenHealthChange.Damage)
                {
                    if (amount > FixedPoint2.Zero)
                        return true;
                }
                return false;
            default:
                return false;
        }
    }
}
