using Content.Shared._KS14.Atmos;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     How a wall exchanges heat with its surroundings, in unscaled watts. Bounds the latent heat it can carry off.
/// </summary>
/// <param name="Conductance">W/K to <paramref name="ConvectionTemperature"/>; zero with nothing around the wall.</param>
/// <param name="RadiativeCoefficient">W/K⁴ to <paramref name="RadiationTemperature"/>.</param>
public readonly record struct KsWallHeatTransfer(
    float Conductance,
    float ConvectionTemperature,
    float RadiativeCoefficient,
    float RadiationTemperature)
{
    /// <summary>
    ///     Watts out of a wall held at <paramref name="wallTemperature"/>; negative flows into it.
    /// </summary>
    public float Power(float wallTemperature)
    {
        var radiationDelta = wallTemperature - RadiationTemperature;
        return Conductance * (wallTemperature - ConvectionTemperature) +
               RadiativeCoefficient * radiationDelta * MathF.Abs(radiationDelta * radiationDelta * radiationDelta);
    }
}

/// <summary>
///     Condensing and boiling at a wall, such as a radiator's, which carries the latent heat to or from its surroundings.
/// </summary>
public sealed partial class KsWallCondensationSystem : EntitySystem
{
    [Dependency] private KsGasThermoSystem _gasThermoSystem = default!;
    [Dependency] private KsLiquidMixtureSystem _liquidMixtureSystem = default!;

    /// <summary>
    ///     Condenses or boils a packet passing a wall, such as a radiator's, at its line's
    ///         <paramref name="linePressure"/> and its own temperature: the wall carries the latent heat to or from its
    ///         surroundings, so a condenser's vapor condenses inside it rather than heating the next pipe.
    /// </summary>
    /// <remarks>
    ///     The packet is held at a constant pressure, as gas flowing along a pipe is, so its partial pressures come from
    ///         <paramref name="linePressure"/> and its mole fractions rather than from its own volume, which is the
    ///         whole net's. Each reagent changes phase towards equilibrium, as far as <paramref name="deltaTime"/> of the
    ///         wall's heat transfer at that reagent's plateau temperature pays for. Liquid only: freezing and sublimation
    ///         are left to the phase step.
    /// </remarks>
    /// <returns>Unscaled joules given to the surroundings: positive from condensing, negative into boiling.</returns>
    public float ExchangeAtWall(GasMixture packet, float linePressure, KsWallHeatTransfer wall, float deltaTime)
    {
        if (packet.Immutable || !packet.FluidCapable || linePressure <= 0f || deltaTime <= 0f)
            return 0f;

        var temperature = packet.Temperature;
        var fluid = packet.Fluid;
        if (fluid == null)
        {
            if (!_liquidMixtureSystem.AnyLinkedGasCondenses(packet, temperature, linePressure))
                return 0f;

            fluid = packet.Fluid = new KsFluidMixture();
        }

        var entries = _liquidMixtureSystem.Gather(packet, fluid);

        // Each reagent's activity in the packet's liquid, as it came to the wall.
        _liquidMixtureSystem.ComputeActivities(entries, temperature);

        var vaporTotal = packet.TotalMoles + fluid.VaporMoles;
        var heatOut = 0f;

        // How dense a supercritical solvent is at line pressure.
        var solventDensity = vaporTotal > 0f
            ? _gasThermoSystem.ReducedSolventDensity(packet, temperature, linePressure / (vaporTotal * Atmospherics.R * temperature))
            : 0f;

        foreach (ref var entry in entries)
        {
            if (entry.Properties.Volatile)
                heatOut += ExchangeEntry(packet, fluid, entry, linePressure, solventDensity, ref vaporTotal, wall, deltaTime);
        }

        // The wall took or gave the latent heat, so the packet keeps its temperature.
        packet.Temperature = temperature;
        if (fluid.IsEmpty)
            packet.Fluid = null;

        return heatOut;
    }

    /// <summary>
    ///     One volatile reagent's phase change at the wall.
    /// </summary>
    /// <param name="vaporTotal">Moles of vapor in the packet, which the change adds to or takes from.</param>
    /// <returns>Unscaled joules given to the surroundings.</returns>
    private static float ExchangeEntry(GasMixture packet, KsFluidMixture fluid, in KsPhaseEntry entry, float linePressure,
        float solventDensity, ref float vaporTotal, KsWallHeatTransfer wall, float deltaTime)
    {
        var temperature = packet.Temperature;
        var properties = entry.Properties;
        var amount = entry.Amount;
        var vaporMoles = properties.Linked ? packet.GetMoles(properties.GasIndex) : amount.Vapor;
        if (amount.Liquid <= 0f && vaporMoles <= 0f)
            return 0f;

        var activity = amount.Liquid > 0f ? entry.Activity : 1f;
        // Raised by a supercritical solvent, which holds what it dissolved past a cold wall too.
        if (solventDensity > 1f)
            activity *= MathF.Exp(KsLiquidMixtureSystem.SupercriticalLogEnhancement(properties, solventDensity, temperature));

        var gap = WallEquilibriumGap(properties, activity, temperature, linePressure, vaporTotal, vaporMoles);
        if (gap < 0f && temperature >= properties.CriticalTemperature)
            return 0f;

        var power = WallPlateauPower(properties, activity, linePressure, vaporTotal, vaporMoles, wall);

        // Condensing needs the wall to shed heat, and boiling needs it to take some in.
        if (gap < 0f ? power <= 0f : power >= 0f)
            return 0f;

        var heatPerMole = (properties.LatentHeat + temperature * (properties.VaporHeatCapacityPerUnit - properties.SpecificHeat)) / properties.MolesPerUnit;
        if (heatPerMole <= 0f)
            return 0f;

        var budgetMoles = MathF.Abs(power) * deltaTime / heatPerMole;
        var moles = gap < 0f
            ? -MathF.Min(MathF.Min(-gap, vaporMoles), budgetMoles)
            : MathF.Min(MathF.Min(gap, amount.Liquid * properties.MolesPerUnit), budgetMoles);
        if (moles == 0f || !float.IsFinite(moles))
            return 0f;

        ApplyWallTransfer(packet, fluid, entry.Key, properties, amount, moles);
        vaporTotal += moles;
        return -(moles * heatPerMole);
    }

    /// <summary>
    ///     Moles of the reagent's vapor short of equilibrium (negative: past it) in a packet held at
    ///         <paramref name="linePressure"/>: the vapor whose share of the packet's vapor gives the saturation
    ///         pressure. Past the line pressure, it all boils.
    /// </summary>
    private static float WallEquilibriumGap(KsFluidReagentProperties properties, float activity, float temperature,
        float linePressure, float vaporTotal, float vaporMoles)
    {
        var saturationPressure = activity * KsPhaseMath.SaturationPressure(properties.VaporizationEntropy, properties.BoilingPoint, temperature);
        var otherVapor = vaporTotal - vaporMoles;
        var equilibriumMoles = saturationPressure < linePressure
            ? saturationPressure * otherVapor / (linePressure - saturationPressure)
            : float.PositiveInfinity;
        return equilibriumMoles - vaporMoles;
    }

    /// <summary>
    ///     Watts out of the wall while the phase change holds it at its plateau: the dew point of the packet's vapor.
    /// </summary>
    private static float WallPlateauPower(KsFluidReagentProperties properties, float activity, float linePressure,
        float vaporTotal, float vaporMoles, KsWallHeatTransfer wall)
    {
        var partialPressure = vaporTotal > 0f ? linePressure * vaporMoles / vaporTotal : 0f;
        var plateau = KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, partialPressure / activity);
        return wall.Power(plateau);
    }

    /// <summary>
    ///     Moves <paramref name="moles"/> from the packet's liquid into its vapor (negative: the other way).
    /// </summary>
    private static void ApplyWallTransfer(GasMixture packet, KsFluidMixture fluid, KsFluidReagentKey key,
        KsFluidReagentProperties properties, KsFluidAmount amount, float moles)
    {
        amount.Liquid -= moles / properties.MolesPerUnit;
        if (properties.Linked)
            packet.AdjustMoles(properties.GasIndex, moles);
        else
            amount.Vapor += moles;

        fluid.SetAmount(key, amount);
    }
}
