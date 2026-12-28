using Content.Shared._KS14.CCVar;
using Content.Shared.ActionBlocker;
using Content.Shared.Movement.Events;
using Content.Shared.Stunnable;
using Robust.Shared.Configuration;
using Robust.Shared.Physics.Events;

namespace Content.Shared._KS14.ZLevel.Physics;

/// <summary>
///     What an entity in transit cannot do: stay on its feet, move itself, get up, or touch anything. Also where
///         others are told that a transit has begun or ended.
/// </summary>
public sealed partial class KsZLevelTransitRestrictionSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private SharedStunSystem _stunSystem = default!;
    [Dependency] private EntityQuery<KnockedDownComponent> _knockedDownQuery = default!;

    private TimeSpan _landingKnockdown;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.ZLevelTransitLandingKnockdown, value => _landingKnockdown = TimeSpan.FromSeconds(value), true);
    }

    [SubscribeLocalEvent]
    private void OnTransitStartup(Entity<KsZLevelTransitComponent> entity, ref ComponentStartup args)
    {
        _actionBlockerSystem.UpdateCanMove(entity.Owner);

        // Nobody stays on their feet through a fall. The duration only governs the sprawl after landing -
        //      OnTransitStandUpAttempt is what keeps the entity down for however long the transit itself lasts.
        // Anything already knocked down is left alone, so this cannot cut a stun short or quietly extend one.
        if (!_knockedDownQuery.HasComponent(entity.Owner))
            _stunSystem.TryKnockdown(entity.Owner, _landingKnockdown, refresh: false, autoStand: true, drop: false);

        var startedEvent = new KsZLevelTransitStartedEvent();
        RaiseLocalEvent(entity.Owner, ref startedEvent);
    }

    [SubscribeLocalEvent]
    private void OnTransitShutdown(Entity<KsZLevelTransitComponent> entity, ref ComponentShutdown args)
    {
        _actionBlockerSystem.UpdateCanMove(entity.Owner);

        var endedEvent = new KsZLevelTransitEndedEvent();
        RaiseLocalEvent(entity.Owner, ref endedEvent);
    }

    [SubscribeLocalEvent]
    private void OnTransitUpdateCanMove(Entity<KsZLevelTransitComponent> entity, ref UpdateCanMoveEvent args)
    {
        // OnTransitShutdown refreshes this while the component is technically still attached.
        if (entity.Comp.LifeStage > ComponentLifeStage.Running)
            return;

        var attemptEvent = new KsZLevelTransitMoveAttemptEvent(true);
        RaiseLocalEvent(entity.Owner, ref attemptEvent);

        if (attemptEvent.Blocked)
            args.Cancel();
    }

    /// <summary>
    ///     Nothing gets to its feet mid-air, however long the fall lasts.
    /// </summary>
    /// <remarks>
    ///     What does most of the work here is actually the transit movement block: <see cref="SharedStunSystem"/>
    ///         gates standing on KnockdownOver, which consults ActionBlocker, so a transiting entity never even
    ///         reaches an attempt. This covers the rest of it, because the crawler branch of TryStanding is the
    ///         only one that raises this event - the branch for everything else drops the knockdown outright.
    ///     So: cancelling here stops a crawler getting up mid-fall even if something has deliberately overridden
    ///         the movement block via <see cref="KsZLevelTransitMoveAttemptEvent"/>.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnTransitStandUpAttempt(Entity<KsZLevelTransitComponent> entity, ref StandUpAttemptEvent args)
    {
        // Autostand is deliberately left alone: the entity should get up by itself once it has landed.
        args.Cancelled = true;
    }

    /// <summary>
    ///     Nothing in transit collides: it is in the air between two floor planes, not standing on the one it
    ///         happens to be drawn over, so it passes through everything until it lands.
    /// </summary>
    /// <remarks>
    ///     Vetoing the contact rather than clearing CanCollide leaves no physics state to save and put back,
    ///         and so nothing that can be left switched off if a transit ends in an unusual way. The engine
    ///         raises this on both bodies of a pair, so subscribing on the transiting one covers both.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnTransitPreventCollide(Entity<KsZLevelTransitComponent> entity, ref PreventCollideEvent args)
    {
        args.Cancelled = true;
    }
}
