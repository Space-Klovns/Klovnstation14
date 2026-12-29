using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Reactions;
using Content.Shared.Atmos;

namespace Content.Server._KS14.Fluidmos.Reactions;

/// <summary>
///     What a reaction takes from and puts into each phase of a reagent, and the energy and heat capacity it has there.
/// </summary>
public static class KsFluidReactionPhases
{
    /// <summary>
    ///     Units of a reagent a reaction must make for the fluid to keep them: enough to clear the table's minimum for that
    ///         phase, or nothing if it's already there. A linked gas has no minimum.
    /// </summary>
    public static float LeastExtentToKeep(KsFluidMixture fluid, KsFluidReagentProperties properties, KsFluidReactionPhase phase)
    {
        if (phase == KsFluidReactionPhase.Vapor && properties.Linked)
            return 0f;

        fluid.TryGetAmount(new KsFluidReagentKey(properties.Id, null), out var amount);
        return phase switch
        {
            KsFluidReactionPhase.Solid => amount.Solid > 0f ? 0f : KsFluidmos.MinLiquidUnits,
            KsFluidReactionPhase.Vapor => amount.Vapor > 0f ? 0f : KsFluidmos.MinVaporMoles / properties.MolesPerUnit,
            _ => amount.Liquid > 0f ? 0f : KsFluidmos.MinLiquidUnits,
        };
    }

    /// <summary>
    ///     A reagent's heat capacity, per unit, in a phase.
    /// </summary>
    public static float HeatCapacity(KsFluidReagentProperties properties, KsFluidReactionPhase phase)
    {
        return phase == KsFluidReactionPhase.Vapor ? properties.VaporHeatCapacityPerUnit : properties.SpecificHeat;
    }

    /// <summary>
    ///     A reagent's energy, per unit, in a phase on top of its heat capacity times the temperature: nothing as solid,
    ///         its heat of fusion as liquid, and its latent heat as well as vapor. The offsets the phase step moves.
    /// </summary>
    public static float EnergyOffset(KsFluidReagentProperties properties, KsFluidReactionPhase phase)
    {
        return phase switch
        {
            KsFluidReactionPhase.Liquid => properties.FusionHeat,
            KsFluidReactionPhase.Vapor => properties.FusionHeat + properties.LatentHeat,
            _ => 0f,
        };
    }

    public static KsFluidReactionPhase ProductPhase(KsFluidReagentProperties properties, KsFluidReactionPhase phase, float temperature, float pressure)
    {
        if (phase != KsFluidReactionPhase.Any)
            return phase;

        if (properties.Volatile &&
            temperature > KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, pressure))
            return KsFluidReactionPhase.Vapor;

        return KsFluidReactionPhase.Liquid;
    }

    /// <summary>
    ///     Units of a reagent a reactant can take from each phase. Only its entry without extra data takes part.
    /// </summary>
    public static Availability Available(GasMixture mixture, KsFluidMixture fluid, KsFluidReagentProperties properties, KsFluidReactionPhase phase)
    {
        fluid.TryGetAmount(new KsFluidReagentKey(properties.Id, null), out var amount);
        var vaporUnits = (properties.Linked ? mixture.GetMoles(properties.GasIndex) : amount.Vapor) / properties.MolesPerUnit;

        return phase switch
        {
            KsFluidReactionPhase.Solid => new Availability(amount.Solid, 0f, 0f),
            KsFluidReactionPhase.Liquid => new Availability(0f, amount.Liquid, 0f),
            KsFluidReactionPhase.Vapor => new Availability(0f, 0f, vaporUnits),
            _ => new Availability(amount.Solid, amount.Liquid, vaporUnits),
        };
    }

    /// <summary>
    ///     Takes <paramref name="units"/> of a reactant, from each phase it reacts from in proportion to what is there.
    /// </summary>
    public static void Consume(GasMixture mixture, KsFluidMixture fluid, KsFluidReagentProperties properties, KsFluidReactionPhase phase, float units)
    {
        var available = Available(mixture, fluid, properties, phase);
        if (available.Total <= 0f)
            return;

        var fraction = MathF.Min(units / available.Total, 1f);
        var key = new KsFluidReagentKey(properties.Id, null);
        fluid.TryGetAmount(key, out var amount);

        amount.Solid -= available.Solid * fraction;
        amount.Liquid -= available.Liquid * fraction;

        var vaporMoles = available.Vapor * fraction * properties.MolesPerUnit;
        if (properties.Linked)
            mixture.AdjustMoles(properties.GasIndex, -MathF.Min(vaporMoles, mixture.GetMoles(properties.GasIndex)));
        else
            amount.Vapor = MathF.Max(0f, amount.Vapor - vaporMoles);

        amount.Solid = MathF.Max(0f, amount.Solid);
        amount.Liquid = MathF.Max(0f, amount.Liquid);
        fluid.SetAmount(key, amount);
    }

    public static void Produce(GasMixture mixture, KsFluidMixture fluid, KsFluidReagentProperties properties, KsFluidReactionPhase phase, float units)
    {
        if (phase == KsFluidReactionPhase.Vapor && properties.Linked)
        {
            mixture.AdjustMoles(properties.GasIndex, units * properties.MolesPerUnit);
            return;
        }

        var key = new KsFluidReagentKey(properties.Id, null);
        fluid.TryGetAmount(key, out var amount);

        switch (phase)
        {
            case KsFluidReactionPhase.Solid:
                amount.Solid += units;
                break;
            case KsFluidReactionPhase.Vapor:
                amount.Vapor += units * properties.MolesPerUnit;
                break;
            default:
                amount.Liquid += units;
                break;
        }

        fluid.SetAmount(key, amount);
    }

    public readonly record struct Availability(float Solid, float Liquid, float Vapor)
    {
        public float Total => Solid + Liquid + Vapor;

        /// <summary>
        ///     The energy offset of a unit taken in proportion from every phase here.
        /// </summary>
        public float MeanEnergyOffset(KsFluidReagentProperties properties)
        {
            var total = Total;
            if (total <= 0f)
                return 0f;

            return (Liquid * EnergyOffset(properties, KsFluidReactionPhase.Liquid) +
                    Vapor * EnergyOffset(properties, KsFluidReactionPhase.Vapor)) / total;
        }

        /// <summary>
        ///     The heat capacity of a unit taken in proportion from every phase here.
        /// </summary>
        public float MeanHeatCapacity(KsFluidReagentProperties properties)
        {
            var total = Total;
            if (total <= 0f)
                return 0f;

            return ((Solid + Liquid) * HeatCapacity(properties, KsFluidReactionPhase.Liquid) +
                    Vapor * HeatCapacity(properties, KsFluidReactionPhase.Vapor)) / total;
        }
    }
}
