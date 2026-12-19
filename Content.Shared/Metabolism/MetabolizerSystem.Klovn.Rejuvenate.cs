using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Rejuvenate;

namespace Content.Shared.Metabolism;

// Rejuvenating empties every solution the body's metabolizers read from, not just the blood.
// BodySystem relays the event (BodySystem.Klovn.Relay.cs).
public sealed partial class MetabolizerSystem
{
    [SubscribeLocalEvent]
    private void OnKsRejuvenate(Entity<MetabolizerComponent> ent, ref BodyRelayedEvent<RejuvenateEvent> args)
    {
        // The bloodstream refills the blood itself; emptying it here would undo that.
        var bloodSolution = TryComp<BloodstreamComponent>(args.Body, out var bloodstream) ? bloodstream.BloodSolutionName : null;

        Entity<MetabolizerComponent, OrganComponent?, SolutionManagerComponent?> organ = (ent.Owner, ent.Comp, null, null);
        _organQuery.Resolve(organ, ref organ.Comp2, logMissing: false);
        _solutionQuery.Resolve(organ, ref organ.Comp3, logMissing: false);

        foreach (var (_, solutionData) in ent.Comp.Solutions)
        {
            if (solutionData.SolutionOnBody && solutionData.SolutionName == bloodSolution)
                continue;

            if (LookupSolution(organ, solutionData, lookupTransfer: false, out _, out var solutionEntity, out _))
                _solutionContainerSystem.RemoveAllSolution(solutionEntity.Value);
        }
    }
}
