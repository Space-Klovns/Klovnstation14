using Content.Shared.Gravity;
using Content.Shared.Stunnable;
using Robust.Shared.Timing;

namespace Content.Shared.Standing;

/*
    There is an upstream bug where after going weightless and getting forced to stand,
        going back to gravity will have you stay standed *even when* you shouldn't be able to
        (like when you have no legs)

    This fixes that by checking for standing again when you are gravved
*/

public sealed partial class StandingStateSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;

    public void InitialiseKlovn()
    {
        base.Initialize();
        SubscribeLocalEvent<StandingStateComponent, WeightlessnessChangedEvent>(KsOnWeightlessnessChanged);
    }

    private void KsOnWeightlessnessChanged(Entity<StandingStateComponent> entity, ref WeightlessnessChangedEvent args)
    {
        // The server's knockdown comes in with the state, and nothing may be added while predictions are being reset: a
        //      mob that can't stand and was predicted off a grid is put back on it then.
        if (_gameTiming.ApplyingState)
            return;

        // Only regaining gravity can put you back down. A deleted entity is detached from its grid on the way
        //      out, which reads as going weightless, and nothing may be added to it then.
        if (args.Weightless || TerminatingOrDeleted(entity) || HasComp<KnockedDownComponent>(entity))
            return;

        var ev = new StandUpAttemptEvent();
        RaiseLocalEvent(entity, ref ev);
        if (!ev.Cancelled)
            return;

        EnsureComp<KnockedDownComponent>(entity);
    }
}
