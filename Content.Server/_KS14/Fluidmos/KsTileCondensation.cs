using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;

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
        return excessMoles > 0f ? MathF.Min(GetFlux(properties, mixture, excessMoles) * seconds, excessMoles) : 0f;
    }

    /// <returns>In moles a second.</returns>
    private static float GetFlux(KsFluidReagentProperties properties, GasMixture mixture, float excessMoles)
    {
        // Condensing is the Hertz-Knudsen flux with its sign reversed.
        var excessPressure = excessMoles * Atmospherics.R * mixture.Temperature / mixture.Volume;
        return KsPhaseMath.HertzKnudsenFlux(KsFluidmos.PuddleHertzKnudsenAlpha, excessPressure, properties.InverseSqrtTwoPiMR, mixture.Temperature);
    }

    /// <summary>
    ///     A tile condensing for a while: everything in its air starts from the same temperature, and warms it together.
    /// </summary>
    /// <param name="heatCapacity">The mixture's, scaled, in J/K.</param>
    /// <param name="minimumUnitsPerSecond">
    ///     The flux shrinks with the excess and would never quite use it up. So this much goes for as long as there is that much
    ///         past saturation.
    /// </param>
    public struct Turn(GasMixture mixture, float heatCapacity, float seconds, float minimumUnitsPerSecond)
    {
        /// <summary>In J, from everything that condensed so far.</summary>
        private float _latentHeat;

        /// <summary>In J/K, of everything that condensed so far.</summary>
        private float _lostHeatCapacity;

        /// <summary>
        ///     How much of a reagent condenses.
        /// </summary>
        /// <remarks>
        ///     No more goes than warms the air to its dew point, where it would stop. Air of nearly nothing but vapor has
        ///         little to take the latent heat up with, and all that condenses in it warms the same air.
        /// </remarks>
        /// <param name="moles">What the mixture holds of the reagent, whatever its data.</param>
        /// <param name="share">Which part of <paramref name="moles"/> to look at.</param>
        /// <returns>The units, and the most it could be.</returns>
        public readonly (float Units, float MaximumUnits) GetUnits(KsFluidReagentProperties properties, float moles, float share = 1f)
        {
            var excessMoles = GetExcessMoles(properties, mixture, moles);
            if (excessMoles <= 0f)
                return default;

            var partialPressure = moles * Atmospherics.R * mixture.Temperature / mixture.Volume;
            var dewPoint = KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, partialPressure);
            var roomToWarm = MathF.Max(dewPoint - mixture.Temperature, 0f);
            var heatRoom = MathF.Max(roomToWarm * (heatCapacity - _lostHeatCapacity) - _latentHeat, 0f);
            var maximumUnits = MathF.Min(excessMoles / properties.MolesPerUnit * share, heatRoom / (properties.LatentHeat + roomToWarm * properties.SpecificHeat));

            var units = MathF.Max(GetFlux(properties, mixture, excessMoles) / properties.MolesPerUnit, minimumUnitsPerSecond) * seconds * share;
            return (MathF.Min(units, maximumUnits), maximumUnits);
        }

        /// <summary>
        ///     Counts what condensed in, for what condenses after it.
        /// </summary>
        public void Condensed(KsFluidReagentProperties properties, float units)
        {
            _latentHeat += units * properties.LatentHeat;
            _lostHeatCapacity += units * properties.SpecificHeat;
        }
    }
}
