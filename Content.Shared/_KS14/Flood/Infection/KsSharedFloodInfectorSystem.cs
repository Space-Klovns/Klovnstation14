using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Interaction;
using Content.Shared.Mech.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// Latches infectors onto bodies, keeps them on their hosts, and takes the actions that shake them off or reanimate the fallen.
/// </summary>
public abstract partial class KsSharedFloodInfectorSystem : EntitySystem
{
    [Dependency] protected MobStateSystem MobStateSystem = default!;
    [Dependency] protected SharedActionsSystem ActionsSystem = default!;
    [Dependency] protected SharedAudioSystem AudioSystem = default!;
    [Dependency] protected SharedBuckleSystem BuckleSystem = default!;
    [Dependency] protected EntityQuery<BuckleComponent> BuckleQuery = default!;
    [Dependency] protected EntityQuery<KsFloodHostComponent> HostQuery = default!;
    [Dependency] protected EntityQuery<StrapComponent> StrapQuery = default!;
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private EntityQuery<ActionComponent> _actionQuery = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;
    [Dependency] private EntityQuery<BloodstreamComponent> _bloodstreamQuery = default!;
    [Dependency] private EntityQuery<BodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;
    [Dependency] private EntityQuery<MechComponent> _mechQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<SiliconLawBoundComponent> _siliconQuery = default!;

    [SubscribeLocalEvent]
    private void OnHostStrapAttempt(Entity<KsFloodHostComponent> entity, ref StrapAttemptEvent args)
    {
        if (args.Buckle.Owner != entity.Comp.Infector)
            args.Cancelled = true;
    }

    // Only a player may let go. The melee HTN's first task when buckled is to unbuckle itself, and an autonomous
    // infector must stay attached until resistance, death or cleanup.
    [SubscribeLocalEvent]
    private void OnHostUnstrapAttempt(Entity<KsFloodHostComponent> entity, ref UnstrapAttemptEvent args)
    {
        if (args.Buckle.Owner == entity.Comp.Infector &&
            (args.User != entity.Comp.Infector || !_actorQuery.HasComp(entity.Comp.Infector)))
            args.Cancelled = true;
    }

    [SubscribeLocalEvent]
    private void OnResistAction(Entity<KsFloodHostComponent> entity, ref KsFloodResistActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !MobStateSystem.IsAlive(entity.Owner) ||
            !StrapQuery.HasComp(entity.Owner) || !IsLatchedTo(entity.Comp.Infector, entity.Owner))
            return;

        // Unbuckle already predicts movement and audio for the user. The server's UnbuckledEvent handler clears the
        // infection and its action.
        args.Handled = true;
        BuckleSystem.Unbuckle(entity.Comp.Infector, entity.Owner);
    }

    // Handled on both sides, or the attacker's client shows an ordinary hit that the server never makes.
    [SubscribeLocalEvent]
    private void OnMeleeHit(Entity<KsFloodInfectorComponent> entity, ref MeleeHitEvent args)
    {
        if (!args.IsHit || args.Handled || args.User != entity.Owner || args.HitEntities.Count == 0 ||
            !_formSystem.IsLiving(entity.Owner))
            return;

        if (entity.Comp.Host != null)
        {
            args.Handled = true;
            return;
        }

        foreach (var targetUid in args.HitEntities)
        {
            if (!TryLatch(entity, targetUid))
                continue;

            args.Handled = true;
            return;
        }
    }

    [SubscribeLocalEvent]
    private void OnReanimateAction(Entity<KsFloodInfectorComponent> entity, ref KsFloodReanimateActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !_formSystem.TryUseAbility(entity.Owner, out _))
            return;

        if (BuckleSystem.IsBuckled(entity.Owner))
            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-held"));
        else if (TryReanimate(entity))
            args.Handled = true;
        else
            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-reanimate"));
    }

    /// <summary>
    /// Whether an infector could latch onto a corpse. Shared by the planner and the latch itself, so that they agree
    /// about which corpses are available.
    /// </summary>
    public bool IsAvailableCorpse(EntityUid uid)
        => IsAvailableHost(uid) && MobStateSystem.IsDead(uid);

    private bool IsAvailableHost(EntityUid uid)
        => CanBeHost(uid) && !StrapQuery.HasComp(uid) && !HostQuery.HasComp(uid);

    /// <summary>
    /// Whether an infector could feed on a body, whatever else is on it.
    /// </summary>
    protected bool CanBeHost(EntityUid uid)
        => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
           _mobStateQuery.HasComp(uid) && _bodyQuery.HasComp(uid) && _bloodstreamQuery.HasComp(uid) &&
           !_siliconQuery.HasComp(uid) && !_mechQuery.HasComp(uid) && !_formQuery.HasComp(uid) &&
           !_containerSystem.IsEntityOrParentInContainer(uid);

    /// <summary>
    /// Whether the infector can latch onto the target now.
    /// </summary>
    protected bool CanLatch(Entity<KsFloodInfectorComponent> entity, EntityUid targetUid)
        => GameTiming.CurTime >= entity.Comp.NextBite && _formSystem.CanAct(entity) && IsAvailableHost(targetUid) &&
           _interactionSystem.InRangeUnobstructed(entity.Owner, targetUid, entity.Comp.LatchRange);

    /// <summary>
    /// Latches the infector onto the target. A player's client predicts it.
    /// </summary>
    public bool TryLatch(Entity<KsFloodInfectorComponent> entity, EntityUid targetUid)
    {
        if (!CanLatch(entity, targetUid))
            return false;

        var hostComponent = EnsureComp<KsFloodHostComponent>(targetUid);
        hostComponent.Infector = entity;
        Dirty(targetUid, hostComponent);

        // The buckle system can't be told who latched, as it wants its users to have hands. Its own sound would then
        // reach a player twice: from their client, and from the server.
        // Put back straight after, as the host may have been something to sit on already.
        var strap = (targetUid, EnsureComp<StrapComponent>(targetUid));
        var buckleSound = BuckleSystem.KsSwapBuckleSound(strap, sound: null);
        var buckled = BuckleSystem.TryBuckle(entity.Owner, null, targetUid, popup: false);
        BuckleSystem.KsSwapBuckleSound(strap, buckleSound);
        if (!buckled)
        {
            ClearHost(targetUid, entity);
            return false;
        }

        AudioSystem.PlayPredicted(entity.Comp.LatchSound, targetUid, entity);
        entity.Comp.Host = targetUid;
        entity.Comp.NextBite = GameTiming.CurTime + entity.Comp.BiteInterval;
        Dirty(entity);
        OnLatched(entity, (targetUid, hostComponent));
        return true;
    }

    /// <summary>
    /// Called once the infector is attached to its host. What follows from it is up to the server.
    /// </summary>
    protected virtual void OnLatched(Entity<KsFloodInfectorComponent> entity, Entity<KsFloodHostComponent> host)
    {
    }

    /// <summary>
    /// Undoes what latching added to a host, unless another infector has it.
    /// </summary>
    protected void ClearHost(EntityUid hostUid, EntityUid infectorUid)
    {
        if (TerminatingOrDeleted(hostUid) || !HostQuery.TryComp(hostUid, out var hostComponent) ||
            hostComponent.Infector != infectorUid || hostComponent.LifeStage >= ComponentLifeStage.Stopping)
            return;

        RemoveResistAction((hostUid, hostComponent));
        RemCompDeferred<KsFloodHostComponent>(hostUid);
        RemCompDeferred<StrapComponent>(hostUid);
    }

    protected void RemoveResistAction(Entity<KsFloodHostComponent> entity)
    {
        if (entity.Comp.ResistAction is not { } actionUid)
            return;

        entity.Comp.ResistAction = null;
        if (_actionQuery.TryComp(actionUid, out var actionComponent) && actionComponent.AttachedEntity == entity.Owner)
            ActionsSystem.RemoveAction(entity.Owner, actionUid);
    }

    /// <summary>
    /// Spends the infector to revive a fallen combat form in range. The client only predicts whether there is one to revive.
    /// </summary>
    public abstract bool TryReanimate(Entity<KsFloodInfectorComponent> entity);

    /// <summary>
    /// Whether the infector is physically attached to the host.
    /// </summary>
    protected bool IsLatchedTo(EntityUid infectorUid, EntityUid hostUid)
        => BuckleQuery.TryComp(infectorUid, out var buckleComponent) && buckleComponent.BuckledTo == hostUid;
}
