using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Projectiles.Penetration;

/// <summary>
///     How much of a round's damage goes into what it hits, so that it deals what going through that takes and no more.
/// </summary>
public static class KsPenetrationMath
{
    /// <summary>
    ///     Below this, two amounts of damage are the same.
    /// </summary>
    private const float DamageTolerance = 1e-6f;

    /// <summary>
    ///     One damage type of a round against one target. What gets through is the lesser of what the target's flat
    ///         reduction leaves and what its percentile resistance does.
    /// </summary>
    private readonly record struct TypeDamage(float BaseDamage, float FlatReduction, float PercentileMultiplier)
    {
        public float Evaluate(float multiplier)
        {
            var flatValue = Math.Max(0f, BaseDamage * multiplier - FlatReduction);
            var percentileValue = BaseDamage * multiplier * PercentileMultiplier;
            return Math.Min(flatValue, percentileValue);
        }

        /// <summary>
        ///     Adds the multipliers where what gets through stops being one straight line and starts on another: where the
        ///         flat reduction is overcome, and where the percentile resistance takes over from it.
        /// </summary>
        public void AddBreakpoints(List<float> breakpoints)
        {
            if (FlatReduction <= 0f)
                return;

            AddBreakpoint(breakpoints, FlatReduction / BaseDamage);
            if (PercentileMultiplier < 1f)
                AddBreakpoint(breakpoints, FlatReduction / (BaseDamage * (1f - PercentileMultiplier)));
        }

        private static void AddBreakpoint(List<float> breakpoints, float multiplier)
        {
            if (multiplier > 0f && float.IsFinite(multiplier))
                breakpoints.Add(multiplier);
        }
    }

    /// <summary>
    ///     Rounds up, or the scaled round would fall just short of what it has to deal.
    /// </summary>
    public static FixedPoint2 QuantizeMultiplier(float multiplier)
    {
        if (!float.IsFinite(multiplier) || multiplier <= 0f)
            return FixedPoint2.Zero;

        return FixedPoint2.NewCeiling(multiplier);
    }

    /// <summary>
    ///     What to multiply <paramref name="damage"/> by for <paramref name="requiredEffectiveDamage"/> of it to get through
    ///         <paramref name="modifierSet"/>. Follows the branches <see cref="DamageSpecifier"/> takes for each damage type.
    /// </summary>
    /// <returns>Zero if no multiplier does.</returns>
    public static float CalculateMultiplier(DamageSpecifier damage, DamageModifierSet? modifierSet, float requiredEffectiveDamage)
    {
        if (!float.IsFinite(requiredEffectiveDamage) || requiredEffectiveDamage <= 0f)
            return 0f;

        if (modifierSet == null)
        {
            var totalDamage = damage.GetTotal().Float();
            return float.IsFinite(totalDamage) && totalDamage > 0f ? requiredEffectiveDamage / totalDamage : 0f;
        }

        var typeDamages = new List<TypeDamage>(damage.DamageDict.Count);
        var breakpoints = new List<float>(damage.DamageDict.Count * 2);
        foreach (var (type, baseDamage) in damage.DamageDict)
        {
            if (baseDamage <= FixedPoint2.Zero)
                continue;

            var typeDamage = GetTypeDamage(damage, modifierSet, type, baseDamage.Float());
            typeDamage.AddBreakpoints(breakpoints);
            typeDamages.Add(typeDamage);
        }

        breakpoints.Sort();
        return Solve(typeDamages, breakpoints, requiredEffectiveDamage);
    }

    private static TypeDamage GetTypeDamage(DamageSpecifier damage, DamageModifierSet modifierSet, ProtoId<DamageTypePrototype> type, float baseDamage)
    {
        modifierSet.FlatReductions.TryGetValue(type, out var flatReduction);

        // A type with no coefficient is not resisted; one of zero is resisted entirely, and adds nothing.
        if (!modifierSet.Coefficients.TryGetValue(type, out var coefficient))
            coefficient = 1f;

        var flatPenetration = 0f;
        var percentilePenetration = 0f;
        damage.FlatPenetration?.TryGetValue(type, out flatPenetration);
        damage.PercentilePenetration?.TryGetValue(type, out percentilePenetration);

        if (!damage.DisableCrossInteraction)
            flatReduction *= 1f - percentilePenetration;

        if (flatReduction > 0f)
            flatReduction = Math.Max(0f, flatReduction - flatPenetration);
        else
            flatReduction -= flatPenetration;

        return new TypeDamage(baseDamage, flatReduction, 1f - (1f - coefficient) * (1f - percentilePenetration));
    }

    /// <summary>
    ///     What gets through only grows with the multiplier, along straight lines between <paramref name="breakpoints"/>
    ///         (sorted): finds the line the required damage is on, and where on it.
    /// </summary>
    private static float Solve(List<TypeDamage> typeDamages, List<float> breakpoints, float requiredDamage)
    {
        var previousMultiplier = 0f;
        var previousDamage = EvaluateTotal(typeDamages, previousMultiplier);
        if (!float.IsFinite(previousDamage))
            return 0f;

        foreach (var nextMultiplier in breakpoints)
        {
            if (nextMultiplier <= previousMultiplier)
                continue;

            var nextDamage = EvaluateTotal(typeDamages, nextMultiplier);
            if (!float.IsFinite(nextDamage))
                break;

            if (previousDamage >= requiredDamage)
                return previousMultiplier;

            if (requiredDamage <= nextDamage)
            {
                return Math.Abs(nextDamage - previousDamage) < DamageTolerance
                    ? nextMultiplier
                    : Interpolate(previousMultiplier, previousDamage, nextMultiplier, nextDamage, requiredDamage);
            }

            previousMultiplier = nextMultiplier;
            previousDamage = nextDamage;
        }

        if (previousDamage >= requiredDamage)
            return previousMultiplier;

        // Past the last breakpoint there is one line, however far: any second point on it will do.
        var stepMultiplier = previousMultiplier + Math.Max(1f, requiredDamage);
        var stepDamage = EvaluateTotal(typeDamages, stepMultiplier);
        if (!float.IsFinite(stepDamage))
            return 0f;

        return Math.Abs(stepDamage - previousDamage) < DamageTolerance
            ? previousMultiplier
            : Interpolate(previousMultiplier, previousDamage, stepMultiplier, stepDamage, requiredDamage);
    }

    private static float EvaluateTotal(List<TypeDamage> typeDamages, float multiplier)
    {
        var totalDamage = 0f;
        foreach (var typeDamage in typeDamages)
        {
            totalDamage += typeDamage.Evaluate(multiplier);
        }

        return totalDamage;
    }

    /// <summary>
    ///     The multiplier at which the line through both points reaches the required damage.
    /// </summary>
    private static float Interpolate(float fromMultiplier, float fromDamage, float toMultiplier, float toDamage, float requiredDamage)
    {
        var multiplier = fromMultiplier + (requiredDamage - fromDamage) * (toMultiplier - fromMultiplier) / (toDamage - fromDamage);
        return float.IsFinite(multiplier) ? multiplier : 0f;
    }
}
