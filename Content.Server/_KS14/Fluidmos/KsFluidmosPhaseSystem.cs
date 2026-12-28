using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Fluidmos.Reactions;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Atmos;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     Moves reagents between solid, liquid and vapor inside fluid-capable atmos mixtures, once per <c>React</c>.
/// </summary>
/// <remarks>
///     <para>
///         One explicit step per call, never iterating or recursing, so the cost per tick is bounded:
///     </para>
///     <list type="bullet">
///         <item>
///             Below the boiling point at the mixture's pressure, evaporation and condensation follow one signed
///                 Hertz–Knudsen term against Raoult's-law equilibrium, capped so it never overshoots.
///         </item>
///         <item>
///             Above it, liquid flashes, limited only by energy, down to that boiling point (and to equilibrium).
///         </item>
///         <item>
///             Freezing and melting are energy-limited plateaus at the melting point; a solid with no liquid of its
///                 own sublimes.
///         </item>
///         <item>
///             Linked gases never condense above their critical temperature.
///         </item>
///     </list>
///     <para>
///         The temperature is recomputed from energy conservation, since a phase change also changes the heat
///             capacity: a unit of liquid is its specific heat, while its vapor is its moles times its gas's molar heat.
///     </para>
/// </remarks>
public sealed partial class KsFluidmosPhaseSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFluidReactionSystem _reactionSystem = default!;
    [Dependency] private KsGasThermoSystem _gasThermoSystem = default!;
    [Dependency] private KsLiquidMixtureSystem _liquidMixtureSystem = default!;

    /// <summary>
    ///     The longest time step a single phase step takes, however long the mixture went unprocessed.
    /// </summary>
    private const float MaxStepSeconds = 2f;

    /// <summary>
    ///     Time step for a mixture's first phase step, which has no previous one to measure from.
    /// </summary>
    private const float FirstStepSeconds = 0.5f;

    /// <summary>
    ///     A step that moved the temperature less than this, and less than <see cref="SettledUnits"/> of any reagent,
    ///         leaves the mixture settled.
    /// </summary>
    private const float SettledTemperature = 0.05f;

    private const float SettledUnits = 0.001f;

    /// <summary>
    ///     Relative pressure change that wakes a settled mixture, such as gas merged in from outside.
    /// </summary>
    private const float SettledPressureFraction = 0.001f;

    /// <summary>
    ///     One phase step for <paramref name="mixture"/>. Does nothing to mixtures that cannot hold fluid.
    /// </summary>
    public void UpdatePhases(GasMixture mixture, IGasMixtureHolder? holder)
    {
        if (mixture.Immutable || !mixture.FluidCapable)
            return;

        if (!TryBeginStep(mixture, holder, out var fluid, out var deltaTime))
            return;

        var entries = _liquidMixtureSystem.Gather(mixture, fluid);
        var step = SetUpStep(mixture, entries, deltaTime);
        var unitsMoved = StepEntries(mixture, fluid, entries, ref step);
        FinishStep(mixture, fluid, step, unitsMoved);
    }

    /// <summary>
    ///     Runs the mixture's reactions, then decides whether its phases need stepping: not those of a dry mixture with
    ///         nothing to condense, nor of a settled one nothing has touched.
    /// </summary>
    /// <param name="deltaTime">Seconds the step covers.</param>
    private bool TryBeginStep(GasMixture mixture, IGasMixtureHolder? holder, [NotNullWhen(true)] out KsFluidMixture? fluid,
        out float deltaTime)
    {
        fluid = mixture.Fluid;
        deltaTime = 0f;

        // Reactions first, so whatever they make settles into its phase on this same step.
        if (fluid != null)
            _reactionSystem.React(mixture, fluid, holder);

        var temperature = mixture.Temperature;

        if (fluid == null)
        {
            // A dry pipe only wakes for a linked gas past saturation, so pumped-in steam can condense.
            if (!_liquidMixtureSystem.AnyLinkedGasCondenses(mixture, temperature))
                return false;

            fluid = mixture.Fluid = new KsFluidMixture();
        }
        else if (IsSettled(mixture, fluid, temperature))
        {
            return false;
        }

        var now = _gameTiming.CurTime;
        deltaTime = fluid.LastPhaseTime is { } lastTime
            ? MathF.Min((float)(now - lastTime).TotalSeconds, MaxStepSeconds)
            : FirstStepSeconds;
        fluid.LastPhaseTime = now;
        return true;
    }

    /// <summary>
    ///     Whether nothing has changed enough since the last step settled for another to do anything.
    /// </summary>
    private bool IsSettled(GasMixture mixture, KsFluidMixture fluid, float temperature)
    {
        if (!fluid.PhaseSettled ||
            fluid.NeedsPhaseStep(_propertiesSystem) ||
            !(MathF.Abs(temperature - fluid.LastTemperature) < SettledTemperature))
            return false;

        // Last, as the pressure has to be worked out.
        var pressure = mixture.Pressure;
        return MathF.Abs(pressure - fluid.LastPressure) <= SettledPressureFraction * MathF.Max(pressure, 1f);
    }

    /// <summary>
    ///     Reads what the step starts from, and fills in the entries' activities.
    /// </summary>
    private PhaseStep SetUpStep(GasMixture mixture, Span<KsPhaseEntry> entries, float deltaTime)
    {
        var temperature = mixture.Temperature;
        var pressure = mixture.Pressure;
        var heatCapacity = _atmosphereSystem.GetHeatCapacity(mixture, applyScaling: false);
        var freeVolume = mixture.FreeVolume;
        var interfaceArea = mixture.Volume * KsFluidmos.PipeInterfaceAreaPerLiter;

        // Each reagent's activity in its liquid (Raoult's mole fraction, times its activity coefficient when it mixes
        //     non-ideally), and the bubble point the liquid flashes down to if it is boiling.
        _liquidMixtureSystem.ComputeActivities(entries, temperature);
        var bubbleTemperature = _liquidMixtureSystem.BubbleTemperature(entries, temperature, pressure, out var flashWeight);

        var solventDensity = freeVolume > 0f ? _gasThermoSystem.ReducedSolventDensity(mixture, temperature, 1f / freeVolume) : 0f;
        return new PhaseStep(heatCapacity, temperature, pressure, freeVolume, interfaceArea, deltaTime, bubbleTemperature, flashWeight, solventDensity);
    }

    /// <summary>
    ///     Moves each entry towards its phases, one after another.
    /// </summary>
    /// <returns>Units that changed phase.</returns>
    private float StepEntries(GasMixture mixture, KsFluidMixture fluid, Span<KsPhaseEntry> entries, ref PhaseStep step)
    {
        var unitsMoved = 0f;
        for (var i = 0; i < entries.Length; i++)
        {
            ref var entry = ref entries[i];
            var properties = entry.Properties;
            ref var amount = ref entry.Amount;
            var before = amount;

            // What is dissolved in it lowers where it freezes; worked out from before this step moved anything.
            var meltingPoint = properties.Freezable
                ? KsLiquidMixtureSystem.EffectiveMeltingPoint(entry)
                : properties.MeltingPoint;

            var belowTriplePoint = IsBelowTriplePoint(properties, step.Pressure, amount.Liquid > 0f ? entry.Activity : 1f, meltingPoint);

            if (properties.Volatile)
                Vaporise(mixture, ref step, properties, ref amount, entry.Activity, belowTriplePoint);

            if (properties.Freezable)
                Freeze(ref step, properties, ref amount, meltingPoint, belowTriplePoint);

            var moved = MathF.Abs(amount.Liquid - before.Liquid) + MathF.Abs(amount.Solid - before.Solid) +
                MathF.Abs(amount.Vapor - before.Vapor) / properties.MolesPerUnit;
            if (moved <= 0f)
                continue;

            unitsMoved += moved;
            fluid.SetAmount(entry.Key, amount);
        }

        return unitsMoved;
    }

    /// <summary>
    ///     Writes the step's temperature back, drops an emptied mixture's fluid, and notes whether it has settled.
    /// </summary>
    private void FinishStep(GasMixture mixture, KsFluidMixture fluid, in PhaseStep step, float unitsMoved)
    {
        mixture.Temperature = step.Temperature;

        if (fluid.IsEmpty)
        {
            mixture.Fluid = null;
            return;
        }

        fluid.LastTemperature = mixture.Temperature;
        fluid.LastPressure = mixture.Pressure;
        fluid.MarkPhaseStepped(_propertiesSystem);
        fluid.PhaseSettled = MathF.Abs(mixture.Temperature - step.StartTemperature) < SettledTemperature && unitsMoved < SettledUnits;
    }

    /// <summary>
    ///     Whether <paramref name="pressure"/> is below the reagent's triple point, where it boils below its melting point
    ///         and so has no stable liquid: carbon dioxide under about 5 atm. It goes straight between solid and gas there.
    ///         Dissolved, it boils higher and melts lower, so a solution holds as a liquid where the pure reagent can't.
    /// </summary>
    /// <param name="activity">Its activity in its liquid, which raises where it boils.</param>
    /// <param name="meltingPoint">Where it melts, lowered by what is dissolved in it.</param>
    private static bool IsBelowTriplePoint(KsFluidReagentProperties properties, float pressure, float activity, float meltingPoint)
    {
        return properties is { Freezable: true, Volatile: true } &&
               KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, pressure / MathF.Min(activity, 1f)) < meltingPoint;
    }

    /// <summary>
    ///     Evaporates or condenses one reagent, or sublimes its solid when it has no liquid.
    /// </summary>
    /// <param name="belowTriplePoint">
    ///     Whether it has no stable liquid here (<see cref="IsBelowTriplePoint"/>): its solid sublimes whatever the
    ///         temperature, and its gas deposits straight back as solid, both at the Hertz–Knudsen rate.
    /// </param>
    /// <param name="activity">
    ///     Its activity in the liquid: Raoult's mole fraction, times its activity coefficient. Unused for a solid.
    /// </param>
    private void Vaporise(GasMixture mixture, ref PhaseStep step, KsFluidReagentProperties properties, ref KsFluidAmount amount,
        float activity, bool belowTriplePoint)
    {
        var molesPerUnit = properties.MolesPerUnit;
        var vaporMoles = properties.Linked ? mixture.GetMoles(properties.GasIndex) : amount.Vapor;
        var temperature = step.Temperature;

        // A solid with no liquid of its own sublimes, from its own phase. Below the triple point that is the only
        //     condensed phase there is, so with no liquid the gas deposits as solid too, even with none there yet.
        var fromSolid = amount.Liquid <= 0f &&
                        (belowTriplePoint ||
                         amount.Solid > 0f && (!properties.Freezable || temperature < properties.MeltingPoint));
        var sourceUnits = fromSolid ? amount.Solid : amount.Liquid;

        if (sourceUnits <= 0f && vaporMoles <= 0f)
            return;

        var canCondense = temperature < properties.CriticalTemperature;
        var latentHeat = fromSolid ? properties.LatentHeat + properties.FusionHeat : properties.LatentHeat;
        var heatCapacityChange = properties.VaporHeatCapacityPerUnit - properties.SpecificHeat;
        var maxLatentMoles = latentHeat > 0f
            ? step.HeatCapacity * KsFluidmos.MaxPhaseDeltaT / latentHeat * molesPerUnit
            : float.PositiveInfinity;
        // A supercritical gas around it dissolves it, raising the vapor it holds in equilibrium. Not boiling: the bubble
        //     point and the flash are left as they were, so it dissolves at the Hertz–Knudsen rate.
        var enhancement = step.SolventDensity > 1f ? MathF.Exp(KsLiquidMixtureSystem.SupercriticalLogEnhancement(properties, step.SolventDensity, temperature)) : 1f;
        float moles;

        if (temperature < properties.MinActiveTemperature && enhancement <= 1f)
        {
            // Its vapor pressure is negligible here: whatever vapor there is condenses.
            if (vaporMoles <= 0f || !canCondense)
                return;

            moles = -MathF.Min(vaporMoles, maxLatentMoles);
        }
        else
        {
            var saturationPressure = KsPhaseMath.SaturationPressure(properties.VaporizationEntropy, properties.BoilingPoint, temperature);

            // Its own phase when it has no liquid in the mixture yet: dissolving into another liquid is Henry's law,
            //     which this does not model.
            var moleFraction = !fromSolid && amount.Liquid > 0f ? activity : 1f;

            var equilibriumMoles = moleFraction * saturationPressure * enhancement * step.FreeVolume / (Atmospherics.R * temperature);
            var gap = equilibriumMoles - vaporMoles;
            if (gap < 0f && !canCondense)
                return;

            // The liquid boils as a whole, at its bubble point: a single reagent's own boiling point at this pressure.
            moles = !fromSolid && gap > 0f && temperature > step.BubbleTemperature && amount.Liquid > 0f
                ? FlashMoles(ref step, properties, moleFraction, latentHeat, heatCapacityChange, gap)
                : DiffuseMoles(step, properties, vaporMoles, moleFraction * saturationPressure * enhancement, gap, maxLatentMoles);
        }

        moles = Math.Clamp(moles, -vaporMoles, sourceUnits * molesPerUnit);
        if (moles == 0f || !float.IsFinite(moles))
            return;

        ApplyVaporisation(mixture, ref step, properties, ref amount, moles, latentHeat, heatCapacityChange, fromSolid);
    }

    /// <summary>
    ///     Moles a boiling liquid flashes off: limited by energy, down to the bubble point at this pressure, and by
    ///         equilibrium. The energy is shared by what each reagent adds to the vapor pressure, so no reagent gets it
    ///         for being first.
    /// </summary>
    /// <param name="gap">Moles short of equilibrium.</param>
    private static float FlashMoles(ref PhaseStep step, KsFluidReagentProperties properties, float moleFraction, float latentHeat,
        float heatCapacityChange, float gap)
    {
        var weight = moleFraction * KsPhaseMath.SaturationPressure(properties.VaporizationEntropy, properties.BoilingPoint, step.StartTemperature);
        var flashShare = step.FlashWeight > 0f ? MathF.Min(weight / step.FlashWeight, 1f) : 1f;
        step.FlashWeight -= weight;

        var units = KsPhaseMath.UnitsToReach(step.HeatCapacity, step.Temperature, step.BubbleTemperature, latentHeat, heatCapacityChange);
        return MathF.Min(MathF.Max(units, 0f) * flashShare * properties.MolesPerUnit, gap);
    }

    /// <summary>
    ///     Moles evaporating (negative: condensing) over the step at the Hertz–Knudsen rate.
    /// </summary>
    /// <param name="vaporPressure">The pressure its vapor would be at in equilibrium.</param>
    /// <param name="gap">Moles short of equilibrium; negative past it.</param>
    private static float DiffuseMoles(in PhaseStep step, KsFluidReagentProperties properties, float vaporMoles, float vaporPressure,
        float gap, float maxLatentMoles)
    {
        var temperature = step.Temperature;
        var partialPressure = vaporMoles * Atmospherics.R * temperature / step.FreeVolume;
        var flux = KsPhaseMath.HertzKnudsenFlux(
            KsFluidmos.HertzKnudsenAlpha,
            vaporPressure - partialPressure,
            properties.InverseSqrtTwoPiMR,
            temperature);
        var moles = flux * step.InterfaceArea * step.DeltaTime;

        // Never overshoot equilibrium, nor move more latent heat than the step allows.
        moles = gap >= 0f ? MathF.Min(moles, gap) : MathF.Max(moles, gap);
        return Math.Clamp(moles, -maxLatentMoles, maxLatentMoles);
    }

    /// <summary>
    ///     Moves <paramref name="moles"/> into the vapor (negative: out of it), with the latent heat.
    /// </summary>
    private static void ApplyVaporisation(GasMixture mixture, ref PhaseStep step, KsFluidReagentProperties properties,
        ref KsFluidAmount amount, float moles, float latentHeat, float heatCapacityChange, bool fromSolid)
    {
        var changedUnits = moles / properties.MolesPerUnit;
        step.Temperature = KsPhaseMath.TemperatureAfter(step.HeatCapacity, step.Temperature, changedUnits, latentHeat, heatCapacityChange);
        step.HeatCapacity += changedUnits * heatCapacityChange;

        if (fromSolid)
            amount.Solid -= changedUnits;
        else
            amount.Liquid -= changedUnits;

        if (properties.Linked)
            mixture.AdjustMoles(properties.GasIndex, moles);
        else
            amount.Vapor += moles;
    }

    /// <summary>
    ///     Freezes liquid below the melting point, or melts solid above it, as far as the sensible heat pays for: the
    ///         mixture sits at the melting point as a slurry until it has.
    /// </summary>
    /// <param name="belowTriplePoint">
    ///     Whether it has no stable liquid here (<see cref="IsBelowTriplePoint"/>). Its solid then never melts, and any
    ///         liquid it has, merged in or condensed at a wall, freezes whatever the temperature, a step's worth of heat
    ///         at a time. Melting it would only have flashed it to gas below the melting point and frozen it again.
    /// </param>
    /// <param name="meltingPoint">
    ///     Where it freezes in this mixture: its melting point, depressed by what is dissolved in it.
    /// </param>
    private static void Freeze(ref PhaseStep step, KsFluidReagentProperties properties, ref KsFluidAmount amount, float meltingPoint,
        bool belowTriplePoint)
    {
        var fusionHeat = properties.FusionHeat;
        if (fusionHeat <= 0f)
            return;

        var temperature = step.Temperature;
        float frozenUnits;

        if (belowTriplePoint)
        {
            if (amount.Liquid <= 0f)
                return;

            frozenUnits = MathF.Min(amount.Liquid, step.HeatCapacity * KsFluidmos.MaxPhaseDeltaT / fusionHeat);
        }
        else if (temperature < meltingPoint && amount.Liquid > 0f)
            frozenUnits = MathF.Min(amount.Liquid, step.HeatCapacity * (meltingPoint - temperature) / fusionHeat);
        else if (temperature > meltingPoint && amount.Solid > 0f)
            frozenUnits = -MathF.Min(amount.Solid, step.HeatCapacity * (temperature - meltingPoint) / fusionHeat);
        else
            return;

        // Freezing releases the heat of fusion; melting takes it. Solid and liquid share a specific heat.
        step.Temperature = KsPhaseMath.TemperatureAfter(step.HeatCapacity, temperature, frozenUnits, -fusionHeat, heatCapacityChangePerUnit: 0f);
        amount.Liquid -= frozenUnits;
        amount.Solid += frozenUnits;
    }

    /// <summary>
    ///     The state one phase step carries from reagent to reagent.
    /// </summary>
    private struct PhaseStep(
        float heatCapacity,
        float temperature,
        float pressure,
        float freeVolume,
        float interfaceArea,
        float deltaTime,
        float bubbleTemperature,
        float flashWeight,
        float solventDensity)
    {
        /// <summary>
        ///     Unscaled J/K, updated as each phase change alters it.
        /// </summary>
        public float HeatCapacity = heatCapacity;

        public float Temperature = temperature;
        public readonly float StartTemperature = temperature;
        public readonly float Pressure = pressure;
        public readonly float FreeVolume = freeVolume;
        public readonly float InterfaceArea = interfaceArea;
        public readonly float DeltaTime = deltaTime;
        /// <summary>
        ///     Kelvin the liquid flashes down to while boiling; infinity while it is not.
        /// </summary>
        public readonly float BubbleTemperature = bubbleTemperature;

        /// <summary>
        ///     What's left of the sum the flash's energy is shared out by, as reagents take their turn at it.
        /// </summary>
        public float FlashWeight = flashWeight;

        /// <summary>
        ///     The mixture's reduced supercritical solvent density, <see cref="KsGasThermoSystem.ReducedSolventDensity(GasMixture, float, float)"/>.
        /// </summary>
        public readonly float SolventDensity = solventDensity;
    }
}
