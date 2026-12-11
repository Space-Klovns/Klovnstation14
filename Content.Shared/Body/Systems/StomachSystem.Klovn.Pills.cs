using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.FixedPoint;

namespace Content.Shared.Body.Systems;

// Swallowed pills go to a second stomach solution, which their own metabolism stage absorbs without the digestion loss.
public sealed partial class StomachSystem
{
    /// <summary>
    /// Holds swallowed pills, which reach the blood without the digestion loss. Shares the stomach's capacity.
    /// </summary>
    public const string KsPillSolutionName = "ksPillStomach";

    [SubscribeLocalEvent]
    private void OnKsMapInit(Entity<StomachComponent> entity, ref MapInitEvent args)
    {
        // EnsureSolution also sets up the manager's own solutions if its MapInit hasn't run yet.
        _solutionContainerSystem.EnsureSolution(entity.Owner, DefaultSolutionName, out var stomach);
        if (_solutionContainerSystem.EnsureSolution(entity.Owner, KsPillSolutionName, out var pills))
            return;

        pills.Comp.Solution.MaxVolume = stomach.Comp.Solution.MaxVolume;
        Dirty(pills);
    }

    /// <summary>
    /// The room left in the stomach, counting what is in both its food and its pill solution.
    /// </summary>
    public FixedPoint2 KsGetAvailableVolume(Entity<StomachComponent?, SolutionManagerComponent?> entity)
    {
        if (!Resolve(entity, ref entity.Comp1, logMissing: false)
            || !_solutionContainerSystem.ResolveSolution((entity, entity.Comp2), DefaultSolutionName, ref entity.Comp1.Solution, out var stomach))
            return FixedPoint2.Zero;

        var available = stomach.AvailableVolume;
        if (_solutionContainerSystem.TryGetSolution((entity, entity.Comp2), KsPillSolutionName, out _, out var pills))
            available -= pills.Volume;

        return FixedPoint2.Max(available, FixedPoint2.Zero);
    }

    /// <summary>
    /// Puts <paramref name="solution"/> into the stomach's <paramref name="solutionName"/> solution, if it names one
    /// other than the main one and the stomach has it.
    /// </summary>
    /// <returns>
    /// False when the main solution should take it instead: no name was given, or the stomach lacks that solution
    /// (one initialised before it was added, loaded from a save), so nothing swallowed is lost.
    /// </returns>
    private bool KsTryTransferToSolution(Entity<StomachComponent?, SolutionManagerComponent?> entity, Solution solution, string? solutionName)
    {
        if (solutionName == null
            || solutionName == DefaultSolutionName
            || !_solutionContainerSystem.TryGetSolution((entity, entity.Comp2), solutionName, out var target, out _))
            return false;

        _solutionContainerSystem.TryAddSolution(target.Value, solution);
        return true;
    }
}
