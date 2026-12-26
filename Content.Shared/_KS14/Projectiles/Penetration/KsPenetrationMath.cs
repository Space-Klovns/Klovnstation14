using System.Linq;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;

namespace Content.Shared._KS14.Projectiles.Penetration;

/// <summary>
///     How much of a round's damage goes into what it hits, so that it deals what going through that takes and no more.
/// </summary>
public static class KsPenetrationMath
{
    public static FixedPoint2 QuantizeMultiplier(float multiplier)
    {
        if (!float.IsFinite(multiplier) || multiplier <= 0f)
            return FixedPoint2.Zero;

        return FixedPoint2.NewCeiling(multiplier);
    }

    /// <summary>
    /// Calculates the multiplier needed to reach the requested effective damage.
    /// This uses the same exact per-damage-type branch logic as the Python reference solver.
    /// </summary>
    public static float CalculateMultiplier(
        DamageSpecifier damage,
        DamageModifierSet? modifierSet,
        float requiredEffectiveDamage)
    {
        if (!float.IsFinite(requiredEffectiveDamage) || requiredEffectiveDamage <= 0f)
            return 0f;

        if (modifierSet == null)
        {
            var totalDamage = damage.GetTotal().Float();
            return float.IsFinite(totalDamage) && totalDamage > 0f ? requiredEffectiveDamage / totalDamage : 0f;
        }

        var typeData = new List<(float BaseDamage, float FlatReduction, float PercentileMultiplier, float ZeroThreshold, float SwitchThreshold)>();
        var breakpoints = new HashSet<float> { 0f };

        foreach (var (type, baseFp) in damage.DamageDict)
        {
            float baseDamage = baseFp.Float();
            if (baseDamage <= 0f)
                continue;

            float flatReduction = 0f;
            float percentileResistCoeff = 1f;

            if (modifierSet != null)
            {
                modifierSet.FlatReductions.TryGetValue(type, out flatReduction);

                // A type with no coefficient is not resisted; one of zero is resisted entirely, and adds nothing.
                if (modifierSet.Coefficients.TryGetValue(type, out var coefficient))
                    percentileResistCoeff = coefficient;
            }

            float flatPen = 0f;
            float percentPen = 0f;

            damage.FlatPenetration?.TryGetValue(type, out flatPen);
            damage.PercentilePenetration?.TryGetValue(type, out percentPen);

            if (!damage.DisableCrossInteraction)
                flatReduction *= 1f - percentPen;

            if (flatReduction > 0f)
                flatReduction = Math.Max(0f, flatReduction - flatPen);
            else
                flatReduction -= flatPen;

            float percentileMultiplier = 1f - (1f - percentileResistCoeff) * (1f - percentPen);

            float zeroThreshold = flatReduction > 0f ? flatReduction / baseDamage : 0f;
            float switchThreshold = flatReduction > 0f && percentileMultiplier < 1f
                ? flatReduction / (baseDamage * (1f - percentileMultiplier))
                : float.PositiveInfinity;

            breakpoints.Add(zeroThreshold);
            if (switchThreshold != float.PositiveInfinity && switchThreshold > 0f)
                breakpoints.Add(switchThreshold);

            typeData.Add((baseDamage, flatReduction, percentileMultiplier, zeroThreshold, switchThreshold));
        }

        var sortedBreakpoints = breakpoints
            .Where(x => x >= 0f && x != float.PositiveInfinity)
            .OrderBy(x => x)
            .ToList();

        if (sortedBreakpoints.Count == 0)
            return 0f;

        float EvaluateTotalDamage(float multiplier)
        {
            if (!float.IsFinite(multiplier))
                return float.NaN;

            float totalDamage = 0f;
            foreach (var (baseDamage, flatReduction, percentileMultiplier, _, _) in typeData)
            {
                float flatValue = Math.Max(0f, baseDamage * multiplier - flatReduction);
                float percentileValue = baseDamage * multiplier * percentileMultiplier;
                float contribution = Math.Min(flatValue, percentileValue);
                if (!float.IsFinite(contribution))
                    return float.NaN;

                totalDamage += contribution;
            }

            return float.IsFinite(totalDamage) ? totalDamage : float.NaN;
        }

        float previousMultiplier = 0f;
        float previousDamage = EvaluateTotalDamage(previousMultiplier);
        if (!float.IsFinite(previousDamage))
        {
            return 0f;
        }

        foreach (var nextMultiplier in sortedBreakpoints)
        {
            if (nextMultiplier <= previousMultiplier)
                continue;

            float nextDamage = EvaluateTotalDamage(nextMultiplier);
            if (!float.IsFinite(nextDamage))
            {
                break;
            }

            if (previousDamage >= requiredEffectiveDamage)
                return previousMultiplier;

            if (requiredEffectiveDamage <= nextDamage)
            {
                if (Math.Abs(nextDamage - previousDamage) < 1e-6f)
                    return nextMultiplier;

                var interpolatedMultiplier = previousMultiplier + (requiredEffectiveDamage - previousDamage) * (nextMultiplier - previousMultiplier) / (nextDamage - previousDamage);
                return float.IsFinite(interpolatedMultiplier) ? interpolatedMultiplier : 0f;
            }

            previousMultiplier = nextMultiplier;
            previousDamage = nextDamage;
        }

        if (previousDamage >= requiredEffectiveDamage)
            return previousMultiplier;

        float stepMultiplier = previousMultiplier + Math.Max(1f, requiredEffectiveDamage);
        float stepDamage = EvaluateTotalDamage(stepMultiplier);
        if (!float.IsFinite(stepDamage))
        {
            return 0f;
        }

        if (Math.Abs(stepDamage - previousDamage) < 1e-6f)
            return previousMultiplier;

        var finalMultiplier = previousMultiplier + (requiredEffectiveDamage - previousDamage) * (stepMultiplier - previousMultiplier) / (stepDamage - previousDamage);
        return float.IsFinite(finalMultiplier) ? finalMultiplier : 0f;
    }
}
