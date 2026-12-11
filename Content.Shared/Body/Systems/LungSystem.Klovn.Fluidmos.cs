using System.Linq;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Robust.Shared.Utility;

namespace Content.Shared.Body.Systems;

public sealed partial class LungSystem
{
    [Dependency] private KsFluidmosPropertiesSystem _ksFluidmosPropertiesSystem = default!;

    /// <summary>
    ///     Breathes in a gas mixture's unlinked vapor, adding it to the lung's solution as reagents in physical units
    ///         (1u = 1g, so a mole is its molar mass in units, about 1/25 of the 1144u a mole of linked gas becomes).
    ///         The vapor then leaves the breath, so the gas merged into <see cref="LungComponent.Air"/> carries none.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The breath holds vapor only (<c>GasTankSystem.RemoveAirOutput</c> leaves liquid and solid behind), and
    ///         anything finer than 0.01u was already returned to the tank at the draw, so nothing is lost here.
    ///         Condensed fluid in the breath, or a lung solution that doesn't resolve, leaves the fluid on the gas for
    ///         the merge guard to report rather than silently deleting it.
    ///     </para>
    ///     <para>
    ///         The caller updates the solution's chemicals afterwards (<see cref="GasToReagent(EntityUid, LungComponent)"/>).
    ///         The vapor takes the solution's temperature, discarding its own heat.
    ///     </para>
    /// </remarks>
    public void KsInhaleUnlinkedVapor(Entity<LungComponent> entity, GasMixture gas)
    {
        if (gas.Fluid is not { } fluid)
            return;

        DebugTools.Assert(fluid.CondensedUnits <= 0f, "A breath carried liquid or solid into a lung.");
        if (fluid.CondensedUnits > 0f)
            return;

        if (fluid.VaporMoles > 0f)
        {
            var (uid, lung) = entity;
            if (!_solutionContainerSystem.ResolveSolution(uid, lung.SolutionName, ref lung.Solution, out var solution))
                return;

            var inhaledSolution = fluid.TakeVaporAsSolution(fluid.VaporMoles, _ksFluidmosPropertiesSystem);
            DebugTools.Assert(fluid.VaporMoles < KsFluidmos.MinVaporMoles, "A breath's vapor did not convert exactly.");
            if (inhaledSolution.Volume > FixedPoint2.Zero)
            {
                inhaledSolution.Temperature = solution.Temperature;
                solution.AddSolution(inhaledSolution, ProtoMan);
            }
        }

        gas.Fluid = null;
        gas.FluidCapable = false;
    }

    /// <summary>
    ///     Moves every reagent in the lung's solution that is not a linked gas to the body's bloodstream, whole and
    ///         unscaled, so nothing is deleted when the lung is cleared on exhale. Lungs only pass on 0.25u of a reagent
    ///         per breath (<c>MetabolismSolutionEntry.TransferRate</c>), which is less than a breath of vapor carries. Gas
    ///         reagents are rebuilt from the lung's air each breath and are left alone.
    /// </summary>
    /// <remarks>
    ///     Call it after the lung has metabolized. Without a body or bloodstream nothing moves, and the exhale clears the
    ///         lung as before.
    /// </remarks>
    public void KsPassUnlinkedVaporToBloodstream(Entity<LungComponent> entity)
    {
        var (uid, lung) = entity;
        if (!TryComp<OrganComponent>(uid, out var organ) || organ.Body is not { } body)
            return;

        if (!_solutionContainerSystem.ResolveSolution(uid, lung.SolutionName, ref lung.Solution, out var lungSolution) ||
            !_solutionContainerSystem.TryGetSolution(body,
                BloodstreamComponent.DefaultBloodSolutionName,
                out var bloodstreamEntity,
                out var bloodstreamSolution))
            return;

        var moved = false;
        foreach (var (reagent, quantity) in lungSolution.Contents.ToArray())
        {
            if (IsGasReagent(reagent.Prototype))
                continue;

            lungSolution.RemoveReagent(reagent, quantity);
            bloodstreamSolution.AddReagent(reagent, quantity);
            moved = true;
        }

        if (!moved)
            return;

        _solutionContainerSystem.UpdateChemicals(lung.Solution.Value);
        _solutionContainerSystem.UpdateChemicals(bloodstreamEntity.Value);
    }

    private bool IsGasReagent(string reagentPrototype)
    {
        foreach (var gasReagent in _atmos.GasReagents)
        {
            if (gasReagent == reagentPrototype)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Adds any unlinked vapor in <paramref name="gas"/> to <paramref name="solution"/> as reagents, without changing
    ///         the gas: for working out what a breath would metabolize.
    /// </summary>
    private void KsAddUnlinkedVaporAsReagents(GasMixture gas, Solution solution)
    {
        if (gas.Fluid is not { } fluid || fluid.VaporMoles <= 0f)
            return;

        solution.AddSolution(fluid.GetVaporAsSolution(_ksFluidmosPropertiesSystem), ProtoMan);
    }
}
