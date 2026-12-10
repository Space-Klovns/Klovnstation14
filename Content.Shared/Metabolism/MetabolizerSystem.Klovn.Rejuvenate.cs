using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Rejuvenate;

namespace Content.Shared.Metabolism;

// KS14: rejuvenating empties every solution the body's metabolizers read from, not just the blood.
public sealed partial class MetabolizerSystem
{
    [Dependency] private BodySystem _ksBody = default!;

    [SubscribeLocalEvent]
    private void OnKsBodyRejuvenate(Entity<BodyComponent> body, ref RejuvenateEvent args)
    {
        _ksBody.RelayEvent(body, args);
    }

    [SubscribeLocalEvent]
    private void OnKsRejuvenate(Entity<MetabolizerComponent> ent, ref BodyRelayedEvent<RejuvenateEvent> args)
    {
        // The bloodstream refills the blood itself; emptying it here would undo that.
        var bloodSolution = TryComp<BloodstreamComponent>(args.Body, out var bloodstream) ? bloodstream.BloodSolutionName : null;

        var organ = new Entity<MetabolizerComponent, OrganComponent?, SolutionManagerComponent?>(ent.Owner, ent.Comp, null, null);
        _organQuery.Resolve(organ, ref organ.Comp2, false);
        _solutionQuery.Resolve(organ, ref organ.Comp3, false);

        foreach (var (_, solutionData) in ent.Comp.Solutions)
        {
            if (solutionData.SolutionOnBody && solutionData.SolutionName == bloodSolution)
                continue;

            if (LookupSolution(organ, solutionData, false, out _, out var solutionEntity, out _))
                _solutionContainerSystem.RemoveAllSolution(solutionEntity.Value);
        }
    }
}
