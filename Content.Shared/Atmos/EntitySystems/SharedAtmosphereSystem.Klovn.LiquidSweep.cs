using Content.Shared._KS14.Fluidmos;

namespace Content.Shared.Atmos.EntitySystems;

/// <summary>
///     Liquid swept along by flows worked out for gas: <see cref="KsSweepLimit"/> holds back what would take the pressures
///         past where the device meant them to end. Flows without liquid are left exactly as they are.
/// </summary>
public abstract partial class SharedAtmosphereSystem
{
    /// <summary>
    ///     Takes the <paramref name="moles"/> of gas and unlinked vapor that the pressures of <paramref name="source"/> and
    ///         <paramref name="receiver"/> drive from one to the other, and the same share of the liquid. The caller merges
    ///         them.
    /// </summary>
    public GasMixture KsRemoveGasShare(GasMixture source, GasMixture receiver, float moles)
    {
        // Where the flow ends by the reckoning it was worked out with: each mole changes each side's pressure by RT/V.
        // The receiver's pressure is without its floor, as KsSweepLimit's is.
        var difference = source.Pressure - receiver.KsPressureWithCondensedUnits(receiver.Fluid?.CondensedUnits ?? 0f)
            - moles * Atmospherics.R * (source.Temperature / source.FreeVolume + receiver.Temperature / receiver.FreeVolume);
        var share = source.KsGasShare(moles);
        return source.RemoveRatio(share * KsSweepThatFits(source, receiver, share, difference));
    }

    /// <summary>
    ///     How much of a pressure-driven flow, from 0 to 1, can move before the liquid coming along takes
    ///         <paramref name="source"/> to less than <paramref name="lowestDifference"/> kPa above
    ///         <paramref name="receiver"/>, or to less than the gas alone would.
    /// </summary>
    /// <param name="share">The share of the source, liquid included, that would flow.</param>
    /// <param name="lowestDifference">0 for a device that only stops the flow from turning back.</param>
    public float KsSweepThatFits(GasMixture source, GasMixture receiver, float share, float lowestDifference)
    {
        if (!(share > 0f) || source.Fluid is not { LiquidUnits: > 0f })
            return 1f;

        return KsLimitSweep(KsLoad(source, MathF.Min(share, 1f)), receiver).ToPressureDifference(source, lowestDifference);
    }

    /// <summary>
    ///     How much of a flow that no pressure drives or stops, from 0 to 1, can move before the liquid coming along packs
    ///         <paramref name="receiver"/> past what a pump may fill it to, and past the pressure it comes from.
    /// </summary>
    /// <param name="share">The share of the source, liquid included, that would flow.</param>
    public float KsForcedShareThatFits(GasMixture source, GasMixture receiver, float share)
    {
        if (!(share > 0f) || source.Fluid is not { LiquidUnits: > 0f })
            return 1f;

        return KsLimitSweep(KsLoad(source, MathF.Min(share, 1f)), receiver)
            .ToForcedPressure(MathF.Max(Atmospherics.MaxOutputPressure, source.Pressure));
    }

    /// <summary>
    ///     The share of a mix that fits its receiver without the liquid coming along taking it past
    ///         <paramref name="highestPressure"/>. One share for both inlets, which keeps their ratio.
    /// </summary>
    /// <param name="molesOne">Gas and unlinked vapor to take from the first inlet by <see cref="GasMixture.KsRemoveGasShare"/>.</param>
    /// <param name="molesTwo">As <paramref name="molesOne"/>, from the second.</param>
    public float KsMixShareThatFits(GasMixture inletOne, float molesOne, GasMixture inletTwo, float molesTwo, GasMixture receiver, float highestPressure)
    {
        if (inletOne.Fluid is not { LiquidUnits: > 0f } && inletTwo.Fluid is not { LiquidUnits: > 0f })
            return 1f;

        var load = KsLoad(inletOne, inletOne.KsGasShare(molesOne)) + KsLoad(inletTwo, inletTwo.KsGasShare(molesTwo));
        return KsLimitSweep(load, receiver).ToReceiverPressure(highestPressure);
    }

    /// <summary>
    ///     The most of <paramref name="fraction"/> of a mixture that the liquid coming along lets into
    ///         <paramref name="receiver"/> before it is past <paramref name="highestPressure"/>.
    /// </summary>
    private float KsFractionThatFits(GasMixture source, GasMixture receiver, float highestPressure, float fraction)
    {
        if (!(fraction > 0f) || source.Fluid is not { LiquidUnits: > 0f })
            return fraction;

        var most = MathF.Min(fraction, 1f);
        var share = KsLimitSweep(KsLoad(source, most), receiver).ToReceiverPressure(highestPressure);
        return share < 1f ? share * most : fraction;
    }

    private KsSweepLimit KsLimitSweep(KsSweptLoad load, GasMixture receiver)
    {
        return new KsSweepLimit(load, receiver, GetHeatCapacity(receiver, applyScaling: true));
    }

    private KsSweptLoad KsLoad(GasMixture source, float share)
    {
        if (!(share > 0f))
            return default;

        var gasHeatCapacity = share * KsGetCompressibleHeatCapacity(source, applyScaling: true);
        var load = new KsSweptLoad(share * source.KsGasAndVaporMoles, gasHeatCapacity, gasHeatCapacity * source.Temperature, 0f, 0f, 0f);
        if (source.Fluid is not { LiquidUnits: > 0f } fluid)
            return load;

        // The solids stay behind. What they hold of the heat is taken by their share of the units, which is close enough here.
        var condensedHeatCapacity = share * GetHeatCapacity(source, applyScaling: true) - gasHeatCapacity;
        var liquidHeatCapacity = MathF.Max(condensedHeatCapacity, 0f) * fluid.LiquidUnits / fluid.CondensedUnits;
        return load with
        {
            LiquidUnits = share * fluid.LiquidUnits,
            LiquidHeatCapacity = liquidHeatCapacity,
            LiquidEnergy = liquidHeatCapacity * source.Temperature,
        };
    }
}
