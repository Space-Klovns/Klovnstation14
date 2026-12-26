using Content.Shared.Atmos;

namespace Content.Server.Atmos.Piping.Unary.EntitySystems;

public sealed partial class GasCanisterSystem
{
    /// <summary>
    ///     Takes a pipe net's fluid out before its gas mixes with a container that cannot hold any, such as a cryo pod's
    ///         air, whose patient would breathe it.
    /// </summary>
    /// <returns>The fluid at the net's temperature, for <see cref="KsReturnFluid"/>; null when it may mix.</returns>
    private static GasMixture? KsTakeFluidFor(GasMixture containerAir, GasMixture pipeNetAir)
    {
        if (containerAir.FluidCapable || pipeNetAir.Fluid is not { } fluid)
            return null;

        pipeNetAir.Fluid = null;
        return new GasMixture(pipeNetAir.Volume) { Temperature = pipeNetAir.Temperature, FluidCapable = true, Fluid = fluid };
    }

    /// <summary>
    ///     Puts back what <see cref="KsTakeFluidFor"/> took, sharing its heat with the mixed gas.
    /// </summary>
    private void KsReturnFluid(GasMixture pipeNetAir, GasMixture? held)
    {
        if (held == null)
            return;

        _atmos.Merge(pipeNetAir, held);
        // The very same fluid rather than Merge's copy, which would forget when it last changed phase or reacted.
        pipeNetAir.Fluid = held.Fluid;
    }
}
