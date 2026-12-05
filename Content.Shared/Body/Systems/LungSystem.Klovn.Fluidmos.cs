using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;

namespace Content.Shared.Body.Systems;

public sealed partial class LungSystem
{
    [Dependency] private KsFluidmosPropertiesSystem _ksFluidmosPropertiesSystem = default!;

    /// <summary>
    ///     Breathes in a gas mixture's unlinked vapor, adding it to the lung's solution as reagents. Liquid and solid are
    ///         not breathed in, so they stay behind in the tank.
    /// </summary>
    /// <remarks>
    ///     Called before the gas is merged into <see cref="LungComponent.Air"/>, which holds gas only.
    /// </remarks>
    public void KsInhaleVapor(Entity<LungComponent> entity, GasMixture gas)
    {
        if (gas.Fluid is not { } fluid)
            return;

        var (uid, lung) = entity;
        if (fluid.VaporMoles > 0f &&
            _solutionContainerSystem.ResolveSolution(uid, lung.SolutionName, ref lung.Solution, out var solution))
        {
            var vapor = fluid.TakeVaporAsSolution(fluid.VaporMoles, _ksFluidmosPropertiesSystem);
            if (vapor.Volume > FixedPoint2.Zero)
            {
                vapor.Temperature = solution.Temperature;
                solution.AddSolution(vapor, ProtoMan);
                _solutionContainerSystem.UpdateChemicals(lung.Solution.Value);
            }
        }

        // Lungs hold gas, never fluid.
        gas.Fluid = null;
        gas.FluidCapable = false;
    }

    /// <summary>
    ///     Adds any unlinked vapor in <paramref name="gas"/> to <paramref name="solution"/> as reagents, without changing
    ///         the gas: for working out what a breath would metabolize.
    /// </summary>
    private void KsAddVaporToSolution(GasMixture gas, Solution solution)
    {
        if (gas.Fluid is not { } fluid || fluid.VaporMoles <= 0f)
            return;

        solution.AddSolution(fluid.GetVaporAsSolution(_ksFluidmosPropertiesSystem), ProtoMan);
    }
}
