using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;

namespace Content.Shared.Body.Systems;

public sealed partial class LungSystem
{
    [Dependency] private KsFluidmosPropertiesSystem _ksFluidmosPropertiesSystem = default!;
    [Dependency] private SharedBloodstreamSystem _bloodstreamSystem = default!;

    /// <summary>
    ///     Breathes in a gas mixture's unlinked vapor, adding it to the lung's solution as reagents in physical units
    ///         (1u = 1g, so a mole is its molar mass in units, about 1/25 of the 1144u a mole of linked gas becomes).
    ///         The vapor then leaves the breath, so the gas merged into <see cref="LungComponent.Air"/> carries none.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The breath holds vapor only (<c>GasTankSystem.RemoveAirOutput</c> leaves liquid and solid behind). A
    ///         solution holds whole 0.01u, so the fraction of a step a breath doesn't fill waits in the lung's
    ///         <see cref="KsLungVaporComponent"/> for the next breath: a dilute tank delivers over many breaths.
    ///         Condensed fluid in the breath is left on the gas for the merge guard to report rather than silently
    ///         deleted.
    ///     </para>
    ///     <para>
    ///         The caller updates the solution's chemicals afterwards (<see cref="GasToReagent(EntityUid, LungComponent)"/>).
    ///         The vapor takes the solution's temperature, discarding its own heat.
    ///     </para>
    /// </remarks>
    /// <returns>What was added to the lung's solution, or null if nothing was.</returns>
    public Solution? KsInhaleUnlinkedVapor(Entity<LungComponent> entity, GasMixture gas)
    {
        if (gas.Fluid is not { } fluid || fluid.CondensedUnits > 0f)
            return null;

        var (uid, lung) = entity;
        var pending = EnsureComp<KsLungVaporComponent>(uid).Pending;
        pending.Add(fluid);
        gas.Fluid = null;

        if (pending.VaporMoles <= 0f ||
            !_solutionContainerSystem.ResolveSolution(uid, lung.SolutionName, ref lung.Solution, out var solution))
            return null;

        var inhaledSolution = pending.TakeVaporAsSolution(pending.VaporMoles, _ksFluidmosPropertiesSystem);
        if (inhaledSolution.Volume <= FixedPoint2.Zero)
            return null;

        inhaledSolution.Temperature = solution.Temperature;
        solution.AddSolution(inhaledSolution, ProtoMan);
        return inhaledSolution;
    }

    /// <summary>
    ///     Moves what <see cref="KsInhaleUnlinkedVapor"/> added to the lung's solution, and the lung did not pass on, to the
    ///         body's bloodstream, whole and unscaled, so nothing is deleted when the lung is cleared on exhale. Lungs
    ///         only pass on 0.25u of a reagent per breath (<c>MetabolismSolutionEntry.TransferRate</c>), which is less
    ///         than a breath of vapor carries.
    /// </summary>
    /// <remarks>
    ///     Call it after the lung has metabolized. Without a body or bloodstream, or if the bloodstream is full, nothing
    ///         moves, and the exhale clears the lung as before.
    /// </remarks>
    public void KsPassInhaledVaporToBloodstream(Entity<LungComponent> entity, Solution? inhaledVapor)
    {
        if (inhaledVapor is not { Volume.Value: > 0 })
            return;

        var (uid, lung) = entity;
        if (!TryComp<OrganComponent>(uid, out var organ) || organ.Body is not { } body ||
            !_solutionContainerSystem.ResolveSolution(uid, lung.SolutionName, ref lung.Solution, out var lungSolution))
            return;

        var toBlood = new Solution();
        foreach (var (reagent, inhaled) in inhaledVapor.Contents)
        {
            var left = lungSolution.GetReagentQuantity(reagent);
            var quantity = FixedPoint2.Min(left, inhaled);
            if (quantity <= FixedPoint2.Zero)
                continue;

            _solutionContainerSystem.RemoveReagent(lung.Solution.Value, reagent, quantity);
            toBlood.AddReagent(reagent, quantity);
        }

        if (toBlood.Volume <= FixedPoint2.Zero)
            return;

        _bloodstreamSystem.TryAddToBloodstream(body, toBlood);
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
