using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;

namespace Content.Server.Medical;

// The analyzer lists the chemicals in a patient's blood and stomach.
public sealed partial class HealthAnalyzerSystem
{
    [Dependency] private BodySystem _ksBody = default!;
    [Dependency] private IPrototypeManager _ksPrototypes = default!;

    private List<ReagentQuantity>? KsGetBloodReagents(EntityUid patient, BloodstreamComponent? bloodstream)
    {
        if (bloodstream == null
            || !_solutionContainerSystem.ResolveSolution(patient, bloodstream.BloodSolutionName, ref bloodstream.BloodSolution, out var blood))
            return null;

        // The same reagents metabolism skips as blood.
        var exclusion = new MetabolismExclusionEvent();
        RaiseLocalEvent(patient, ref exclusion);

        var reagents = new List<ReagentQuantity>();
        foreach (var quantity in blood.Contents)
        {
            if (!exclusion.Reagents.Contains(quantity.Reagent))
                reagents.Add(quantity);
        }

        return reagents;
    }

    private List<ReagentQuantity>? KsGetStomachReagents(EntityUid patient)
    {
        if (!_ksBody.TryGetOrgansWithComponent<StomachComponent>(patient, out var stomachs))
            return null;

        // Food and pill solutions together, as the patient would think of one stomach.
        var total = new Solution();
        foreach (var stomach in stomachs)
        {
            if (_solutionContainerSystem.TryGetSolution(stomach.Owner, StomachSystem.DefaultSolutionName, out _, out var food))
                total.AddSolution(food, _ksPrototypes);
            if (_solutionContainerSystem.TryGetSolution(stomach.Owner, StomachSystem.KsPillSolutionName, out _, out var pills))
                total.AddSolution(pills, _ksPrototypes);
        }

        return [.. total.Contents];
    }
}
