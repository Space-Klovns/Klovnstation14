using Content.Shared._KS14.Fluidmos;
using Robust.Shared.Utility;

namespace Content.Shared.Atmos;

public sealed partial class GasMixture
{
    /// <summary>
    ///     Reagents this mixture carries as solid, liquid and unlinked vapor. Null unless any are present, so dry air and
    ///         dry pipes pay one null check. Liquid and solid only ever go into a <see cref="FluidCapable"/> mixture, vapor
    ///         into any that isn't immutable, tile air included.
    /// </summary>
    [DataField]
    public KsFluidMixture? Fluid;

    /// <summary>
    ///     Whether this mixture may hold liquid and solid, and has a phase step: set by its owner (pipe nets, canisters, tanks), and inherited
    ///         by packets split off it. Opt-in, because tile mixtures are reassigned in too many places for an opt-out to
    ///         be safe. Not saved; the owner sets it again.
    /// </summary>
    [ViewVariables]
    public bool FluidCapable;

    /// <summary>
    ///     Volume left to the gas, in litres, after liquid and solid displace their share. Never below
    ///         <see cref="KsFluidmos.MinFreeVolumeFraction"/> of the volume.
    /// </summary>
    [ViewVariables]
    public float FreeVolume
    {
        get
        {
            if (Fluid == null)
                return Volume;

            return MathF.Max(Volume - Fluid.CondensedUnits * KsFluidmos.LitersPerUnit,
                Volume * KsFluidmos.MinFreeVolumeFraction);
        }
    }

    /// <summary>
    ///     What a transfer divides by: gas moles, plus unlinked vapor, plus liquid weighted by
    ///         <see cref="KsFluidmos.LiquidPseudoMolesPerUnit"/>. <see cref="TotalMoles"/> stays gas-only, so gas
    ///         fractions keep their meaning.
    /// </summary>
    [ViewVariables]
    public float TransferMoles
    {
        get
        {
            if (Fluid == null)
                return TotalMoles;

            return KsGasAndVaporMoles + Fluid.LiquidUnits * KsFluidmos.LiquidPseudoMolesPerUnit;
        }
    }

    /// <summary>
    ///     Gas moles plus unlinked vapor moles: what <see cref="TransferMoles"/> is without the liquid's pseudo-moles, and
    ///         what <see cref="Pressure"/> counts. What a draw that leaves the liquid behind divides by.
    /// </summary>
    [ViewVariables]
    public float KsGasAndVaporMoles => TotalMoles + (Fluid?.VaporMoles ?? 0f);

    /// <summary>
    ///     What a device that works its flow out in moles has to draw from: gas and unlinked vapor, which sweep the liquid along
    ///         (<see cref="KsRemoveGasShare"/>), or the liquid by <see cref="TransferMoles"/> when it is all there is.
    /// </summary>
    [ViewVariables]
    public float KsDrawableMoles => KsGasAndVaporMoles > 0f ? KsSweepingMoles : TransferMoles;

    /// <summary>
    ///     The gas and unlinked vapor <see cref="Pressure"/> stands for: more than there is where the pressure is
    ///         <see cref="KsFluidmos.MinLiquidPressure"/>. A flow worked out from that pressure is a share of this.
    /// </summary>
    private float KsSweepingMoles => Fluid is { LiquidUnits: > 0f }
        ? MathF.Max(KsGasAndVaporMoles, KsFluidmos.MinLiquidPressure * FreeVolume / (Atmospherics.R * Temperature))
        : KsGasAndVaporMoles;

    /// <summary>
    ///     Pressure with fluid present: gas and vapor over the free volume, plus a hydraulic term once liquid and solid
    ///         overfill past the free-volume floor. Never below <see cref="KsFluidmos.MinLiquidPressure"/> with liquid.
    /// </summary>
    private float KsFluidPressure(KsFluidMixture fluid)
    {
        var pressure = KsPressureWithCondensedUnits(fluid.CondensedUnits);
        return fluid.LiquidUnits > 0f ? MathF.Max(pressure, KsFluidmos.MinLiquidPressure) : pressure;
    }

    /// <summary>
    ///     What <see cref="Pressure"/> would be if this mixture held <paramref name="condensedUnits"/> of liquid and solid,
    ///         with its gas, vapor and temperature unchanged, and without <see cref="KsFluidmos.MinLiquidPressure"/>. For
    ///         flows that must not overshoot.
    /// </summary>
    public float KsPressureWithCondensedUnits(float condensedUnits)
    {
        return KsPressureOf(KsGasAndVaporMoles, Temperature, Volume, condensedUnits);
    }

    /// <summary>
    ///     The pressure of <paramref name="moles"/> of gas and vapor sharing <paramref name="volume"/> litres with
    ///         <paramref name="condensedUnits"/> of liquid and solid, without <see cref="KsFluidmos.MinLiquidPressure"/>.
    /// </summary>
    public static float KsPressureOf(float moles, float temperature, float volume, float condensedUnits)
    {
        if (volume <= 0)
            return 0f;

        var condensedVolume = condensedUnits * KsFluidmos.LitersPerUnit;
        var freeVolume = MathF.Max(volume - condensedVolume, volume * KsFluidmos.MinFreeVolumeFraction);
        return moles * Atmospherics.R * temperature / freeVolume + KsHydraulicPressureOf(volume, condensedVolume);
    }

    /// <summary>
    ///     The part of <see cref="Pressure"/> that liquid and solid make by overfilling the volume, rather than gas. Exactly
    ///         zero without them. For flows worked out from moles, which can't see it.
    /// </summary>
    [ViewVariables]
    public float KsHydraulicPressure => Fluid != null && Volume > 0f
        ? KsHydraulicPressureOf(Volume, Fluid.CondensedUnits * KsFluidmos.LitersPerUnit)
        : 0f;

    private static float KsHydraulicPressureOf(float volume, float condensedVolume)
    {
        var fullVolume = volume * (1f - KsFluidmos.MinFreeVolumeFraction);
        return condensedVolume > fullVolume
            ? MathF.Min(KsFluidmos.HydraulicStiffness * (condensedVolume - fullVolume) / volume * 100f, KsFluidmos.MaxHydraulicPressure)
            : 0f;
    }

    /// <summary>
    ///     Splits off <paramref name="ratio"/> of the liquid only, with no gas, at this mixture's temperature.
    /// </summary>
    public GasMixture RemoveLiquidRatio(float ratio)
    {
        var removed = new GasMixture(Volume) { Temperature = Temperature, FluidCapable = FluidCapable };
        if (Fluid == null || Immutable)
            return removed;

        removed.Fluid = Fluid.RemoveLiquidRatio(ratio);
        if (removed.Fluid.IsEmpty)
            removed.Fluid = null;

        return removed;
    }

    /// <summary>
    ///     Takes <paramref name="moles"/> of gas and unlinked vapor, and the same share of the liquid, as gas flowing along a pipe sweeps its
    ///         liquid with it. For flows worked out from pressures, which only gas and vapor make. Nothing here keeps the liquid
    ///         from overfilling where it goes: use <c>SharedAtmosphereSystem.KsRemoveGasShare</c>, or fit the moles to it
    ///         first with <c>KsMixShareThatFits</c>.
    /// </summary>
    /// <remarks>
    ///     Taking such a flow by <see cref="TransferMoles"/>, which counts liquid too, would move only a sliver of that gas
    ///         out of a net holding much liquid, and a condenser full of refrigerant would choke on its own liquid. Below
    ///         <see cref="KsFluidmos.MinLiquidPressure"/> the flow is worked out from more gas than there is, so it is a share
    ///         of that: a share of the trace there is would be all of the liquid, back and forth every update.
    /// </remarks>
    public GasMixture KsRemoveGasShare(float moles)
    {
        return RemoveRatio(KsGasShare(moles));
    }

    /// <summary>
    ///     The share of this mixture that <see cref="KsRemoveGasShare"/> takes. NaN if there is nothing to take.
    /// </summary>
    public float KsGasShare(float moles)
    {
        return MathF.Min(moles / (KsGasAndVaporMoles > 0f ? KsSweepingMoles : TransferMoles), 1f);
    }

    /// <summary>
    ///     Gives this mixture's fluid back to <paramref name="origin"/>, for draws that must take gas only (gas
    ///         grenades), and leaves this mixture unable to hold fluid.
    /// </summary>
    public void ReturnFluidTo(GasMixture origin)
    {
        var returned = origin.KsTryAddFluid(Fluid);
        DebugTools.Assert(returned, "Fluid returned to a mixture that cannot hold it, which it cannot have come from.");

        Fluid = null;
        FluidCapable = false;
    }

    /// <summary>
    ///     Adds <paramref name="fraction"/> of every phase of <paramref name="fluid"/>, which is not modified. The caller
    ///         merges the temperature.
    /// </summary>
    /// <returns>False if there was fluid to add and this mixture cannot hold any, in which case nothing changed.</returns>
    public bool KsTryAddFluid(KsFluidMixture? fluid, float fraction = 1f)
    {
        if (fluid is not { IsEmpty: false })
            return true;

        if (Immutable || !FluidCapable && fluid.CondensedUnits > 0f)
            return false;

        Fluid ??= new KsFluidMixture(fluid.Count);
        Fluid.Add(fluid, fraction);
        return true;
    }

    /// <summary>
    ///     Moves <paramref name="ratio"/> of the unlinked vapor, and no gas or liquid, into <paramref name="receiver"/>. The
    ///         caller merges the temperature if the two differ.
    /// </summary>
    public void KsMoveVaporTo(GasMixture receiver, float ratio = 1f)
    {
        if (Immutable || Fluid is not { VaporMoles: > 0f } fluid)
            return;

        receiver.KsTryAddFluid(fluid.RemoveRatio(ratio, includeLiquid: false));
        if (fluid.IsEmpty)
            Fluid = null;
    }

    /// <summary>
    ///     The fluid half of <see cref="CopyFrom"/>. A copy holds what it copied, or its fluid is dropped at the next merge.
    /// </summary>
    private void KsCopyFluid(GasMixture sample)
    {
        // Atmos archives every active tile each cycle, so tile air keeps its table. A pipe's also knows when it last had a
        //     phase step, which a copy must not go by.
        if (!FluidCapable && Fluid is { } fluid && sample.Fluid is { } sampleFluid)
        {
            if (!ReferenceEquals(fluid, sampleFluid))
                fluid.CopyFrom(sampleFluid);
        }
        else
        {
            Fluid = sample.Fluid?.Clone();
        }

        FluidCapable = sample.FluidCapable;
    }

    /// <summary>
    ///     The fluid half of <see cref="RemoveRatio"/>.
    /// </summary>
    private void KsSplitFluid(GasMixture removed, float ratio, bool includeLiquid)
    {
        removed.FluidCapable = FluidCapable;
        if (Fluid == null || Immutable || ratio <= 0f)
            return;

        // A draw with nothing of the fluid to take, as vapor-only draws on a net of liquid are, makes no table for it. The
        //     split would still have counted as a change to the source, which its next phase step looks for.
        if (Fluid.VaporMoles == 0f && (!includeLiquid || Fluid.LiquidUnits == 0f))
        {
            if (!Fluid.IsEmpty)
                Fluid.Reagents.Recount();

            return;
        }

        var removedFluid = Fluid.RemoveRatio(ratio, includeLiquid);
        if (!removedFluid.IsEmpty)
            removed.Fluid = removedFluid;
    }
}
