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
    ///     What a solution holds may round to this much more than it should.
    /// </summary>
    private const float KsRoundingUnits = 0.01f;

    /// <summary>
    ///     Breathes in a gas mixture's unlinked vapor, adding it to the lung's solution as reagents in physical units
    ///         (1u = 1g, so a mole is its molar mass in units, about 1/25 of the 1144u a mole of linked gas becomes).
    ///         The vapor then leaves the breath, so the gas merged into <see cref="LungComponent.Air"/> carries none.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The breath holds vapor only (<c>GasTankSystem.RemoveAirOutput</c> leaves liquid and solid behind). A
    ///         solution holds whole 0.01u, so the fraction of a step a breath doesn't fill waits in the lung's
    ///         <see cref="KsLungVaporComponent"/> for the next breath: a dilute tank delivers over many breaths. What the
    ///         lung has no room for beside the breath's gas waits there too, or it would push out the oxygen.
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
        if (gas.Fluid is { CondensedUnits: > 0f })
            return null;

        var (uid, lung) = entity;
        if (gas.Fluid is { } fluid)
        {
            EnsureComp<KsLungVaporComponent>(uid).Pending.Add(fluid);
            gas.Fluid = null;
        }

        // A breath without vapor takes in what waits as well.
        if (!TryComp<KsLungVaporComponent>(uid, out var vaporComponent) || vaporComponent.Pending is not { VaporMoles: > 0f } pending ||
            !_solutionContainerSystem.ResolveSolution(uid, lung.SolutionName, ref lung.Solution, out var solution))
            return null;

        var share = MathF.Min(KsGetRoomBesideGas(lung, solution, gas) / pending.GetVaporUnits(_ksFluidmosPropertiesSystem), 1f);
        var inhaledSolution = pending.TakeVaporAsSolution(pending.VaporMoles * share, _ksFluidmosPropertiesSystem);
        if (inhaledSolution.Volume <= FixedPoint2.Zero)
            return null;

        inhaledSolution.Temperature = solution.Temperature;
        solution.AddSolution(inhaledSolution, ProtoMan);
        return inhaledSolution;
    }

    /// <summary>
    ///     How many units of vapor a lung can take along with the gas in <paramref name="breath"/>, besides what already
    ///         waits in its <see cref="KsLungVaporComponent"/>. Any vapor in the breath itself doesn't count.
    /// </summary>
    public float KsGetRoomForVapor(Entity<LungComponent> entity, GasMixture breath)
    {
        var (uid, lung) = entity;
        if (!_solutionContainerSystem.ResolveSolution(uid, lung.SolutionName, ref lung.Solution, out var solution))
            return 0f;

        var waiting = TryComp<KsLungVaporComponent>(uid, out var vaporComponent)
            ? vaporComponent.Pending.GetVaporUnits(_ksFluidmosPropertiesSystem)
            : 0f;
        return MathF.Max(KsGetRoomBesideGas(lung, solution, breath) - waiting, 0f);
    }

    /// <summary>
    ///     Units a lung's solution still has room for once the gas in the lung and in <paramref name="breath"/> is in it.
    /// </summary>
    private float KsGetRoomBesideGas(LungComponent lung, Solution solution, GasMixture breath)
    {
        var gasSolution = new Solution();
        GasToReagent(lung.Air, gasSolution);
        GasToReagent(breath, gasSolution);
        return MathF.Max((float)(solution.AvailableVolume - gasSolution.Volume) - KsRoundingUnits, 0f);
    }

    /// <summary>
    ///     Moves what <see cref="KsInhaleUnlinkedVapor"/> added to the lung's solution, and the lung did not pass on, to the
    ///         body's bloodstream, unscaled, so nothing is deleted when the lung is cleared on exhale. Lungs
    ///         only pass on 0.25u of a reagent per breath (<c>MetabolismSolutionEntry.TransferRate</c>), which is less
    ///         than a breath of vapor carries.
    /// </summary>
    /// <remarks>
    ///     Call it after the lung has metabolized. What the bloodstream has no room for waits in the lung's
    ///         <see cref="KsLungVaporComponent"/> for the next breath, and so does all of it without a bloodstream.
    /// </remarks>
    public void KsPassInhaledVaporToBloodstream(Entity<LungComponent> entity, Solution? inhaledVapor)
    {
        if (inhaledVapor is not { Volume.Value: > 0 })
            return;

        var (uid, lung) = entity;
        if (!_solutionContainerSystem.ResolveSolution(uid, lung.SolutionName, ref lung.Solution, out var lungSolution))
            return;

        var leftOver = new Solution();
        foreach (var (reagent, inhaled) in inhaledVapor.Contents)
        {
            var left = lungSolution.GetReagentQuantity(reagent);
            var quantity = FixedPoint2.Min(left, inhaled);
            if (quantity <= FixedPoint2.Zero)
                continue;

            _solutionContainerSystem.RemoveReagent(lung.Solution.Value, reagent, quantity);
            leftOver.AddReagent(reagent, quantity);
        }

        if (leftOver.Volume <= FixedPoint2.Zero)
            return;

        // Takes what fits out of it.
        if (TryComp<OrganComponent>(uid, out var organ) && organ.Body is { } body &&
            TryComp<BloodstreamComponent>(body, out var bloodstreamComponent) &&
            _solutionContainerSystem.TryGetSolution(body, bloodstreamComponent.BloodSolutionName, out var bloodEntity, out var bloodSolution) &&
            bloodSolution.AvailableVolume > FixedPoint2.Zero)
            _solutionContainerSystem.TryTransferSolution(bloodEntity.Value, leftOver, leftOver.Volume);

        EnsureComp<KsLungVaporComponent>(uid).Pending.AddSolutionAsVapor(leftOver, _ksFluidmosPropertiesSystem);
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
