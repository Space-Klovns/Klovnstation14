using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint; // KS14

namespace Content.Shared.Body.Systems;

public sealed partial class StomachSystem : EntitySystem
{
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;

    public const string DefaultSolutionName = "stomach";

    // KS14 start
    /// <summary>
    /// Holds swallowed pills, which reach the blood without the digestion loss. Shares the stomach's capacity.
    /// </summary>
    public const string KsPillSolutionName = "ksPillStomach";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StomachComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<StomachComponent> ent, ref MapInitEvent args)
    {
        // EnsureSolution also sets up the manager's own solutions if its MapInit hasn't run yet.
        _solutionContainerSystem.EnsureSolution(ent.Owner, DefaultSolutionName, out var stomach);
        if (_solutionContainerSystem.EnsureSolution(ent.Owner, KsPillSolutionName, out var pills))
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
    // KS14 end

    public bool CanTransferSolution(Entity<StomachComponent?, SolutionManagerComponent?> entity, Solution solution)
    {
        return Resolve(entity, ref entity.Comp1, logMissing: false)
            && _solutionContainerSystem.ResolveSolution((entity, entity.Comp2), DefaultSolutionName, ref entity.Comp1.Solution, out var stomachSolution)
            // TODO: For now no partial transfers. Potentially change by design
            && solution.Volume <= KsGetAvailableVolume(entity) /* KS14: was stomachSolution.CanAddSolution(solution), the pill solution shares the room */;
    }

    public bool TryTransferSolution(Entity<StomachComponent?, SolutionManagerComponent?> entity, Solution solution, string? solutionName = null /* KS14 */)
    {
        if (!Resolve(entity, ref entity.Comp1, logMissing: false)
            || !_solutionContainerSystem.ResolveSolution((entity, entity.Comp2), DefaultSolutionName, ref entity.Comp1.Solution)
            || !CanTransferSolution(entity, solution))
            return false;

        // KS14 start: an edible can send its contents to another stomach solution, such as the pill one
        if (solutionName != null && solutionName != DefaultSolutionName)
        {
            if (!_solutionContainerSystem.TryGetSolution((entity, entity.Comp2), solutionName, out var target, out _))
                return false;

            _solutionContainerSystem.TryAddSolution(target.Value, solution);
            return true;
        }
        // KS14 end

        _solutionContainerSystem.TryAddSolution(entity.Comp1.Solution.Value, solution);
        return true;
    }
}
