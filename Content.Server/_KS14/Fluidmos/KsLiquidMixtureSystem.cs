using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     The solution model the phase step and the wall exchange work from: which reagents a mixture has to step, each one's
///         activity in its liquid, where that liquid boils and where its solids melt.
/// </summary>
/// <remarks>
///     <see cref="Gather"/> hands out this system's own scratch, which the other calls fill and read, so nothing gathers
///         again while a caller is still stepping.
/// </remarks>
public sealed partial class KsLiquidMixtureSystem : EntitySystem
{
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;

    /// <summary>
    ///     Least activity <see cref="EffectiveMeltingPoint"/> uses, so a trace of a reagent is not depressed without
    ///         limit.
    /// </summary>
    private const float MinFreezingActivity = 0.1f;

    /// <summary>
    ///     The gathered entries, and what the activity and bubble point sums need one of per entry. Kept between steps and
    ///         grown to the most entries seen, as a step is not re-entrant.
    /// </summary>
    private KsPhaseEntry[] _entryScratch = [];

    private float[] _molesScratch = [];
    private float[] _liquidActivityScratch = [];
    private float[] _entropyScratch = [];
    private float[] _boilingPointScratch = [];

    /// <summary>
    ///     Pairwise Margules parameters and miscibility for one step, kept between steps: refinery pipes hold enough
    ///         reagents that a square table of them is too big for the stack.
    /// </summary>
    private float[] _margulesScratch = [];

    private bool[] _miscibleScratch = [];

    /// <summary>
    ///     The volatile reagents to step, with their amounts: every entry, plus each linked gas present with no entry of
    ///         its own.
    /// </summary>
    /// <returns>The entries, good until the next call.</returns>
    public Span<KsPhaseEntry> Gather(GasMixture mixture, KsFluidMixture fluid)
    {
        var byGas = _propertiesSystem.ByGas;
        EnsureScratch(fluid.Reagents.Count + byGas.Length);
        var count = 0;

        for (var i = 0; i < fluid.Reagents.Count; i++)
        {
            var key = fluid.Reagents.GetKey(i);
            if (_propertiesSystem.TryGetProperties(key.Prototype, out var properties))
                _entryScratch[count++] = new KsPhaseEntry(key, properties, fluid.Reagents.GetAmount(i));
        }

        for (var gas = 0; gas < byGas.Length; gas++)
        {
            if (byGas[gas] is not { } properties || mixture.GetMoles(gas) <= KsFluidmos.MinVaporMoles)
                continue;

            var key = new KsFluidReagentKey(properties.Id, null);
            if (!fluid.Reagents.ContainsKey(key))
                _entryScratch[count++] = new KsPhaseEntry(key, properties, default);
        }

        return _entryScratch.AsSpan(0, count);
    }

    private void EnsureScratch(int count)
    {
        if (_entryScratch.Length >= count)
            return;

        _entryScratch = new KsPhaseEntry[count];
        _molesScratch = new float[count];
        _liquidActivityScratch = new float[count];
        _entropyScratch = new float[count];
        _boilingPointScratch = new float[count];
    }

    /// <summary>
    ///     Whether any linked gas in a dry mixture is past saturation, below its critical temperature.
    /// </summary>
    /// <param name="linePressure">
    ///     The pressure a packet flows at, which sets its partial pressures by mole fraction. Without it, they come from
    ///         the mixture's own volume.
    /// </param>
    public bool AnyLinkedGasCondenses(GasMixture mixture, float temperature, float? linePressure = null)
    {
        var byGas = _propertiesSystem.ByGas;
        for (var gas = 0; gas < byGas.Length; gas++)
        {
            if (byGas[gas] is not { } properties)
                continue;

            var moles = mixture.GetMoles(gas);
            if (moles <= KsFluidmos.MinVaporMoles || temperature >= properties.CriticalTemperature || !properties.Volatile)
                continue;

            if (temperature < properties.MinActiveTemperature)
                return true;

            var partialPressure = linePressure is { } pressure
                ? pressure * moles / mixture.TotalMoles
                : moles * Atmospherics.R * temperature / mixture.Volume;
            if (partialPressure > KsPhaseMath.SaturationPressure(properties.VaporizationEntropy, properties.BoilingPoint, temperature))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Fills each entry's <see cref="KsPhaseEntry.Activity"/> with its liquid activity, <c>x γ</c>: its share of the
    ///         moles of the liquid phase it is in, times its two-suffix Margules activity coefficient. An entry with no
    ///         liquid gets 1, being its own phase.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         With no reagent that mixes non-ideally, this is Raoult's mole fraction over all the liquid, exactly as
    ///             before activity coefficients existed, and costs no lookups.
    ///     </para>
    ///     <para>
    ///         Otherwise <c>ln γ_i = Σ_j A_ij x_j - ½ Σ_j Σ_k A_jk x_j x_k</c>, over the reagents in <c>i</c>'s liquid
    ///             phase. Reagents of immiscible families are in separate phases, so oil and water each keep their own
    ///             full vapor pressure; a reagent in no family dissolves in every phase.
    ///     </para>
    /// </remarks>
    public void ComputeActivities(Span<KsPhaseEntry> entries, float temperature)
    {
        var moles = _molesScratch.AsSpan(0, entries.Length);

        var totalMoles = 0f;
        var anyInteractions = false;
        for (var i = 0; i < entries.Length; i++)
        {
            moles[i] = entries[i].Amount.Liquid * entries[i].Properties.MolesPerUnit;
            totalMoles += moles[i];
            anyInteractions |= moles[i] > 0f && entries[i].Properties.HasInteractions;
        }

        if (!anyInteractions)
        {
            FillIdealActivities(entries, moles, totalMoles);
            return;
        }

        FillPairTables(entries, temperature);
        FillInteractingActivities(entries, moles);
    }

    /// <summary>
    ///     Raoult's mole fraction over all the liquid, for when nothing in it mixes non-ideally.
    /// </summary>
    private static void FillIdealActivities(Span<KsPhaseEntry> entries, ReadOnlySpan<float> moles, float totalMoles)
    {
        for (var i = 0; i < entries.Length; i++)
        {
            entries[i].Activity = moles[i] > 0f && totalMoles > 0f ? moles[i] / totalMoles : 1f;
            entries[i].FreezingGamma = 1f;
            entries[i].PhaseMoles = totalMoles;
        }
    }

    /// <summary>
    ///     Looks up each pair's Margules parameter and miscibility once for the step, into the scratch tables.
    /// </summary>
    private void FillPairTables(ReadOnlySpan<KsPhaseEntry> entries, float temperature)
    {
        var count = entries.Length;
        if (_margulesScratch.Length < count * count)
        {
            _margulesScratch = new float[count * count];
            _miscibleScratch = new bool[count * count];
        }

        var margules = _margulesScratch.AsSpan(0, count * count);
        var miscible = _miscibleScratch.AsSpan(0, count * count);
        for (var i = 0; i < count; i++)
        {
            margules[i * count + i] = 0f;
            miscible[i * count + i] = true;

            // The table is symmetric, so each pair is looked up once.
            for (var j = i + 1; j < count; j++)
            {
                var first = entries[i].Properties;
                var second = entries[j].Properties;
                margules[i * count + j] = margules[j * count + i] = KsPhaseMath.MargulesAt(_propertiesSystem.Interaction(first, second), temperature);
                miscible[i * count + j] = miscible[j * count + i] = !_propertiesSystem.Immiscible(first, second);
            }
        }
    }

    /// <summary>
    ///     Activities within each liquid phase, from the tables <see cref="FillPairTables"/> filled.
    /// </summary>
    private void FillInteractingActivities(Span<KsPhaseEntry> entries, Span<float> moles)
    {
        var count = entries.Length;
        var margules = _margulesScratch.AsSpan(0, count * count);
        var miscible = _miscibleScratch.AsSpan(0, count * count);

        for (var i = 0; i < count; i++)
        {
            var phase = 0f;
            for (var j = 0; j < count; j++)
            {
                if (miscible[i * count + j])
                    phase += moles[j];
            }

            entries[i].PhaseMoles = phase;
            if (phase <= 0f)
            {
                entries[i].Activity = 1f;
                entries[i].FreezingGamma = 1f;
                continue;
            }

            var gamma = ActivityCoefficient(i, moles, margules, miscible, phase);
            entries[i].Activity = moles[i] > 0f ? moles[i] / phase * gamma : 1f;
            entries[i].FreezingGamma = gamma;

            // Its solid counts as melted here, as it does for the mole fraction that goes with this. Otherwise the
            //     coefficient would rise as a reagent froze out, and freezing would raise its own freezing point.
            var solidMoles = entries[i].Amount.Solid * entries[i].Properties.MolesPerUnit;
            if (solidMoles > 0f)
            {
                var liquidMoles = moles[i];
                moles[i] = liquidMoles + solidMoles;
                entries[i].FreezingGamma = ActivityCoefficient(i, moles, margules, miscible, phase + solidMoles);
                moles[i] = liquidMoles;
            }
        }
    }

    /// <summary>
    ///     <c>γ_i</c> for the moles given, within the liquid phase of <paramref name="phase"/> moles that <c>i</c> is in. A
    ///         pair across immiscible families doesn't interact, even in the eyes of a reagent that dissolves in both.
    /// </summary>
    private static float ActivityCoefficient(int i, ReadOnlySpan<float> moles, ReadOnlySpan<float> margules, ReadOnlySpan<bool> miscible, float phase)
    {
        var count = moles.Length;
        var logGamma = 0f;
        for (var j = 0; j < count; j++)
        {
            if (moles[j] <= 0f || !miscible[i * count + j])
                continue;

            var fractionJ = moles[j] / phase;
            logGamma += margules[i * count + j] * fractionJ;

            // -½ Σ_j Σ_k over the pairs, which is -Σ over each unordered pair once.
            for (var k = j + 1; k < count; k++)
            {
                if (moles[k] <= 0f || !miscible[i * count + k] || !miscible[j * count + k])
                    continue;

                logGamma -= margules[j * count + k] * fractionJ * moles[k] / phase;
            }
        }

        return MathF.Exp(Math.Clamp(logGamma, -KsPhaseMath.MaxMargules, KsPhaseMath.MaxMargules));
    }

    /// <summary>
    ///     The temperature a boiling liquid flashes down to at <paramref name="pressure"/>: its bubble point, where the
    ///         reagents' activities times their saturation pressures sum to it. Infinity while the liquid is not boiling.
    /// </summary>
    /// <remarks>
    ///     A liquid of one reagent boils at that reagent's own boiling point at the pressure, as before mixtures had a
    ///         bubble point; a minimum-boiling azeotrope or an oil-and-water mixture boils below either of its parts.
    /// </remarks>
    /// <param name="flashWeight">The sum the flash's energy is shared out by: each reagent's activity times its saturation pressure.</param>
    public float BubbleTemperature(ReadOnlySpan<KsPhaseEntry> entries, float temperature, float pressure, out float flashWeight)
    {
        var count = entries.Length;
        var liquidActivities = _liquidActivityScratch.AsSpan(0, count);
        var entropies = _entropyScratch.AsSpan(0, count);
        var boilingPoints = _boilingPointScratch.AsSpan(0, count);

        // An entry that doesn't boil takes no part in the sum, so it reads as nothing.
        liquidActivities.Clear();
        entropies.Clear();
        boilingPoints.Clear();

        var sum = 0f;
        var boilingCount = 0;
        var single = -1;
        for (var i = 0; i < count; i++)
        {
            var properties = entries[i].Properties;
            if (!properties.Volatile || entries[i].Amount.Liquid <= 0f)
                continue;

            var activity = entries[i].Activity;
            liquidActivities[i] = activity;
            entropies[i] = properties.VaporizationEntropy;
            boilingPoints[i] = properties.BoilingPoint;
            sum += activity * KsPhaseMath.SaturationPressure(properties.VaporizationEntropy, properties.BoilingPoint, temperature);
            boilingCount++;
            single = i;
        }

        flashWeight = sum;
        if (sum <= pressure)
            return float.PositiveInfinity;

        // With one volatile reagent, its activity times its saturation pressure is the whole of the vapor pressure.
        if (boilingCount == 1)
        {
            var properties = entries[single].Properties;
            return KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, pressure / entries[single].Activity);
        }

        return KsPhaseMath.BubbleTemperature(liquidActivities, entropies, boilingPoints, pressure, temperature);
    }

    /// <summary>
    ///     The temperature an entry's solid and its solution are in equilibrium at: its melting point, lowered by what is
    ///         dissolved in its liquid. <c>Tm' = Tm / (1 - ln(x γ) / k_fus)</c>, the freezing-point depression (and ideal
    ///         solubility) equation.
    /// </summary>
    /// <remarks>
    ///     <c>x</c> counts the entry's own solid as if it had melted, so a little ice in a lot of something else melts
    ///         only as far as the heat and the depression allow, not all at once; and it never falls below
    ///         <see cref="MinFreezingActivity"/>.
    /// </remarks>
    public static float EffectiveMeltingPoint(in KsPhaseEntry entry)
    {
        var properties = entry.Properties;
        var amount = entry.Amount;
        var molesPerUnit = properties.MolesPerUnit;
        var ownMoles = (amount.Liquid + amount.Solid) * molesPerUnit;
        var solutionMoles = entry.PhaseMoles + amount.Solid * molesPerUnit;
        if (ownMoles <= 0f || solutionMoles <= 0f || properties.FusionEntropy <= 0f)
            return properties.MeltingPoint;

        var activity = Math.Clamp(ownMoles / solutionMoles * entry.FreezingGamma, MinFreezingActivity, 1f);
        if (activity >= 1f)
            return properties.MeltingPoint;

        return properties.MeltingPoint / (1f - MathF.Log(activity) / properties.FusionEntropy);
    }

    /// <summary>
    ///     The log of how far a supercritical solvent of <paramref name="solventDensity"/> raises the reagent's vapor
    ///         pressure. Nothing for a linked reagent past its own critical temperature, whose gas is the solvent.
    /// </summary>
    public static float SupercriticalLogEnhancement(KsFluidReagentProperties properties, float solventDensity, float temperature)
    {
        if (solventDensity <= 1f || properties.Linked && temperature >= properties.CriticalTemperature)
            return 0f;

        return KsPhaseMath.SupercriticalLogEnhancement(solventDensity, properties.SupercriticalAffinity);
    }
}
