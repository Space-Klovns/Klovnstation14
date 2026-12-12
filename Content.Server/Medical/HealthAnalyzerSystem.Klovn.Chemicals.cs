using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;

namespace Content.Server.Medical;

// The analyzer lists the chemicals in a patient's blood and stomach.
public sealed partial class HealthAnalyzerSystem
{
    [Dependency] private BodySystem _ksBodySystem = default!;
    [Dependency] private StomachSystem _ksStomachSystem = default!;

    private List<ReagentQuantity>? KsGetBloodReagents(Entity<BloodstreamComponent?> patient)
    {
        if (patient.Comp is not { } bloodstream
            || !_solutionContainerSystem.ResolveSolution(patient.Owner, bloodstream.BloodSolutionName, ref bloodstream.BloodSolution, out var blood))
            return null;

        // The same reagents metabolism skips as blood.
        var exclusion = new MetabolismExclusionEvent();
        RaiseLocalEvent(patient.Owner, ref exclusion);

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
        if (!_ksBodySystem.TryGetOrgansWithComponent<StomachComponent>(patient, out var stomachs))
            return null;

        // Food and pill solutions together, as the patient would think of one stomach.
        var total = new Solution();
        foreach (var stomach in stomachs)
        {
            total.AddSolution(_ksStomachSystem.KsGetContents(stomach.Owner), ProtoMan);
        }

        return [.. total.Contents];
    }
}
