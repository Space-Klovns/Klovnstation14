using Content.Shared._KS14.Hallucinations;
using Content.Shared.ActionBlocker;
using Content.Shared.Random.Helpers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Hallucinations;

/// <summary>
///     Decides when each victim perceives something, and what.
/// </summary>
public sealed partial class KsHallucinationDirectorSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private KsPrivateHallucinationSystem _privateHallucinationSystem = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Victims first: there are few, and none at all outside an occupied zone.
        var query = EntityQueryEnumerator<KsHallucinationVictimComponent, ActorComponent>();
        while (query.MoveNext(out var uid, out var victimComponent, out var actorComponent))
        {
            UpdateVictim((uid, victimComponent), actorComponent.PlayerSession);
        }
    }

    private void UpdateVictim(Entity<KsHallucinationVictimComponent> victim, ICommonSession session)
    {
        var curTime = _gameTiming.CurTime;
        if (victim.Comp.NextEvent > curTime ||
            !ProtoMan.TryIndex(victim.Comp.Profile, out var profile) ||
            profile.GetStage(curTime - victim.Comp.EnteredAt) is not { } stage)
            return;

        // The first interval is only rolled here, so nothing happens on entry itself.
        if (victim.Comp.NextEvent != null)
        {
            // Left due, so it happens once they are conscious again.
            if (!_actionBlockerSystem.CanConsciouslyPerformAction(victim.Owner))
                return;

            SendOne(session, stage.Pool);
        }

        victim.Comp.NextEvent = curTime + _random.Next(stage.MinInterval, stage.MaxInterval);
    }

    /// <summary>
    ///     Draws from the pool until something can be sent: a line with nobody to credit doesn't use up the turn.
    /// </summary>
    private void SendOne(ICommonSession session, Dictionary<ProtoId<KsHallucinationPrototype>, float> pool)
    {
        var remaining = new Dictionary<ProtoId<KsHallucinationPrototype>, float>(pool);
        while (remaining.Count > 0)
        {
            if (_privateHallucinationSystem.TrySend(session, _random.PickAndTake(remaining)))
                return;
        }
    }
}
