using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.FixedPoint;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     How fast vapor condenses out of a tile's air onto its floor: one law for linked gas
///         (<see cref="KsCondensationReaction"/>) and unlinked vapor (<see cref="Vapor.KsTileVaporCondensationSystem"/>).
/// </summary>
/// <remarks>
///     Every reagent condenses past its own saturation pressure, whatever else is in the air or the puddle. Puddles boil and
///         evaporate each reagent by its own curve as well, so the two agree on where to stop. Raoult's law here alone would
///         have a mixed puddle drink vapor that it then boils off.
/// </remarks>
public static class KsTileCondensation
{
    /// <summary>
    ///     Moles past saturation: none at or above the critical temperature or within
    ///         <see cref="KsFluidmos.SupersaturationMargin"/>, which keeps a puddle and its tile from trading the same vapor
    ///         back and forth.
    /// </summary>
    /// <param name="moles">What <paramref name="mixture"/> holds of the reagent as linked gas or vapor.</param>
    public static float GetExcessMoles(KsFluidReagentProperties properties, GasMixture mixture, float moles)
    {
        var temperature = mixture.Temperature;
        if (!properties.Volatile || mixture.Volume <= 0f || temperature <= 0f || temperature >= properties.CriticalTemperature)
            return 0f;

        var saturationPressure = KsPhaseMath.SaturationPressure(properties.VaporizationEntropy, properties.BoilingPoint, temperature);
        var saturationMoles = saturationPressure * mixture.Volume / (Atmospherics.R * temperature);
        return moles > saturationMoles * (1f + KsFluidmos.SupersaturationMargin) ? moles - saturationMoles : 0f;
    }

    /// <summary>
    ///     Moles that condense over <paramref name="seconds"/>: the Hertz–Knudsen flux over the tile's floor, one square
    ///         metre, at the puddle coefficient, capped at <see cref="GetExcessMoles"/>.
    /// </summary>
    /// <inheritdoc cref="GetExcessMoles"/>
    public static float GetCondensingMoles(KsFluidReagentProperties properties, GasMixture mixture, float moles, float seconds)
    {
        var excessMoles = GetExcessMoles(properties, mixture, moles);
        if (excessMoles <= 0f)
            return 0f;

        // Condensing is the Hertz-Knudsen flux with its sign reversed.
        var excessPressure = excessMoles * Atmospherics.R * mixture.Temperature / mixture.Volume;
        var flux = KsPhaseMath.HertzKnudsenFlux(KsFluidmos.PuddleHertzKnudsenAlpha, excessPressure, properties.InverseSqrtTwoPiMR, mixture.Temperature);
        return MathF.Min(flux * seconds, excessMoles);
    }

    /// <summary>
    ///     Whole hundredths of a unit, the least a puddle can take, that condense over <paramref name="seconds"/>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The flux shrinks with the excess and would never quite use it up: over a cycle the last few units come to
    ///             less than 0.01u, and would stay in the air for good. So 0.01u goes whenever there is that much past
    ///             saturation.
    ///     </para>
    ///     <para>
    ///         No more goes than warms the air to its dew point, where it would stop. Air of nearly nothing but vapor has
    ///             little to take the latent heat up with.
    ///     </para>
    /// </remarks>
    /// <param name="heatCapacity">The mixture's, scaled, in J/K.</param>
    /// <inheritdoc cref="GetExcessMoles"/>
    public static float GetCondensingUnits(KsFluidReagentProperties properties, GasMixture mixture, float moles, float heatCapacity, float seconds)
    {
        var condensingMoles = GetCondensingMoles(properties, mixture, moles, seconds);
        if (condensingMoles <= 0f)
            return 0f;

        var excessUnits = GetExcessMoles(properties, mixture, moles) / properties.MolesPerUnit;
        var units = MathF.Min(MathF.Max(condensingMoles / properties.MolesPerUnit, (float)FixedPoint2.Epsilon), excessUnits);

        var partialPressure = moles * Atmospherics.R * mixture.Temperature / mixture.Volume;
        var dewPoint = KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, partialPressure);
        var roomToWarm = MathF.Max(dewPoint - mixture.Temperature, 0f);
        units = MathF.Min(units, roomToWarm * heatCapacity / (properties.LatentHeat + roomToWarm * properties.SpecificHeat));
        return (float)FixedPoint2.New(units);
    }
}
