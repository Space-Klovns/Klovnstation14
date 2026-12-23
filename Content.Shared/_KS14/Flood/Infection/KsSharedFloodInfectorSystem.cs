using System.Linq;
using System.Numerics;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.VentCrawling;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Effects;
using Content.Shared.Examine;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// Decides which bodies infectors latch onto, and takes the actions that shake them off or reanimate the fallen.
/// What holds them there is <see cref="KsFloodLatchSystem"/>.
/// </summary>
public abstract partial class KsSharedFloodInfectorSystem : EntitySystem
{
    [Dependency] protected MobStateSystem MobStateSystem = default!;
    [Dependency] protected SharedActionsSystem ActionsSystem = default!;
    [Dependency] protected SharedAudioSystem AudioSystem = default!;
    [Dependency] protected KsFloodLatchSystem LatchSystem = default!;
    [Dependency] protected EntityQuery<KsFloodHostComponent> HostQuery = default!;
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedColorFlashEffectSystem _colorFlashSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private EntityQuery<ActionComponent> _actionQuery = default!;
    [Dependency] private EntityQuery<BloodstreamComponent> _bloodstreamQuery = default!;
    [Dependency] private EntityQuery<BodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;
    [Dependency] private EntityQuery<KsFloodInfectorComponent> _infectorQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFloodInfectorComponent> entity, ref ExaminedEvent args)
    {
        // Not Host, which only the infector's own player is sent.
        if (!LatchSystem.TryGetHost(entity, out var hostUid) || TerminatingOrDeleted(hostUid))
            return;

        using (args.PushKsGroup(nameof(KsFloodInfectorComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString(MobStateSystem.IsDead(hostUid)
                ? "ks-flood-examine-converting"
                : "ks-flood-examine-feeding"));
        }
    }

    [SubscribeLocalEvent]
    private void OnHostExamined(Entity<KsFloodHostComponent> entity, ref ExaminedEvent args)
    {
        if (TerminatingOrDeleted(entity.Comp.Infector) || !LatchSystem.IsLatched(entity.Comp.Infector))
            return;

        using (args.PushKsGroup(nameof(KsFloodHostComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString(MobStateSystem.IsDead(entity)
                ? "ks-flood-examine-host-dead"
                : "ks-flood-examine-host-living"));
        }
    }

    [SubscribeLocalEvent]
    private void OnCanEnterVent(Entity<KsFloodInfectorComponent> entity, ref KsCanEnterVentEvent args)
        => args.Cancelled |= entity.Comp.Host != null;

    [SubscribeLocalEvent]
    private void OnResistAction(Entity<KsFloodHostComponent> entity, ref KsFloodResistActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !MobStateSystem.IsAlive(entity.Owner) ||
            !LatchSystem.IsLatchedTo(entity.Comp.Infector, entity.Owner))
            return;

        args.Handled = true;
        TearOff(entity.Comp.Infector, entity.Owner, entity.Owner);
    }

    // Only a player is shown the alert. An autonomous infector stays on until resistance, death or cleanup.
    [SubscribeLocalEvent]
    private void OnReleaseAlert(Entity<KsFloodInfectorComponent> entity, ref KsFloodReleaseAlertEvent args)
    {
        if (args.Handled || entity.Comp.Host is not { } hostUid || !_formSystem.IsLiving(entity.Owner))
            return;

        args.Handled = true;
        TearOff(entity, hostUid, entity);
    }

    [SubscribeLocalEvent]
    private void OnKsFloodDetached(Entity<KsFloodInfectorComponent> entity, ref KsFloodDetachedEvent args)
        => EndFeeding(entity, args.HostUid);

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

        // A wide swing hits several, in no order the player chose, and reaches here before anyone is asked whether
        // they may be attacked.
        foreach (var targetUid in ByAim(entity, args.HitEntities, args.Direction))
        {
            if (!_actionBlockerSystem.CanAttack(entity.Owner, targetUid) || !TryLatch(entity, targetUid))
                continue;

            args.Handled = true;
            return;
        }

        // The attack still lands as an ordinary hit, which looks like the infector will not take the body.
        foreach (var targetUid in args.HitEntities)
        {
            if (!CanBeHost(targetUid) || MobStateSystem.IsAlive(targetUid))
                continue;

            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-latch"));
            return;
        }
    }

    /// <summary>
    /// What was hit, from nearest to the direction of the swing to furthest. A light hit has no direction, and one target.
    /// </summary>
    private IEnumerable<EntityUid> ByAim(EntityUid infectorUid, IReadOnlyList<EntityUid> targets, Vector2? direction)
    {
        if (direction is not { } aim)
            return targets;

        var origin = _transformSystem.GetWorldPosition(infectorUid);
        var aimAngle = aim.ToAngle();
        return targets.OrderBy(targetUid => Math.Abs(
            Angle.ShortestDistance(aimAngle, (_transformSystem.GetWorldPosition(targetUid) - origin).ToAngle()).Theta));
    }

    [SubscribeLocalEvent]
    private void OnReanimateAction(Entity<KsFloodInfectorComponent> entity, ref KsFloodReanimateActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !_formSystem.TryUseAbility(entity.Owner, out _))
            return;

        if (_formSystem.IsHeld(entity.Owner))
            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-held"));
        else if (TryReanimate(entity))
            args.Handled = true;
        else
            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-reanimate"));
    }

    /// <summary>
    /// Whether an infector could latch onto someone who is down for good: a corpse, or someone in critical condition.
    /// Shared by the planner and the latch itself, so that they agree about which bodies are available.
    /// </summary>
    public bool IsAvailableBody(EntityUid uid)
        => IsAvailableHost(uid) && MobStateSystem.IsIncapacitated(uid);

    private bool IsAvailableHost(EntityUid uid)
        => CanBeHost(uid) && !HostQuery.HasComp(uid);

    /// <summary>
    /// Whether an infector could feed on a body, whatever else is on it.
    /// </summary>
    protected bool CanBeHost(EntityUid uid)
        => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
           _mobStateQuery.HasComp(uid) && _bodyQuery.HasComp(uid) && _bloodstreamQuery.HasComp(uid) &&
           !_formQuery.HasComp(uid) &&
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

        var host = LatchSystem.Attach(entity, targetUid);
        AudioSystem.PlayPredicted(entity.Comp.LatchSound, targetUid, entity);
        ShowLatch(entity, targetUid);
        entity.Comp.Host = targetUid;
        entity.Comp.NextBite = GameTiming.CurTime + entity.Comp.BiteInterval;
        Dirty(entity);
        OnLatched(entity, host);
        return true;
    }

    /// <summary>
    /// Shows everyone but the host that an infector has just latched on.
    /// </summary>
    private void ShowLatch(EntityUid infectorUid, EntityUid hostUid)
    {
        // The infector's own client matches the server's popup to the one it predicted.
        _popupSystem.PopupEntity(
            KsPopupMessage.Create("ks-flood-latched-others", ("target", Identity.Entity(hostUid, EntityManager))),
            hostUid, Filter.Pvs(hostUid, entityManager: EntityManager).RemovePlayerByAttachedEntity(hostUid),
            recordReplay: true, PopupType.MediumCaution);

        // A flash is not matched up, so the server leaves out whoever predicted it.
        _colorFlashSystem.RaiseEffect(Color.Red, new List<EntityUid> { hostUid },
            Filter.Pvs(hostUid, entityManager: EntityManager).RemovePlayerByAttachedEntity(infectorUid));
    }

    /// <summary>
    /// Called once the infector is attached to its host. What follows from it is up to the server.
    /// </summary>
    protected virtual void OnLatched(Entity<KsFloodInfectorComponent> entity, Entity<KsFloodHostComponent> host)
    {
    }

    /// <summary>
    /// Takes the infector off by someone's own effort, which can be heard.
    /// </summary>
    private void TearOff(EntityUid infectorUid, EntityUid hostUid, EntityUid userUid)
    {
        if (_infectorQuery.TryComp(infectorUid, out var infectorComponent))
            AudioSystem.PlayPredicted(infectorComponent.DetachSound, hostUid, userUid);

        LatchSystem.Detach(infectorUid);
    }

    /// <summary>
    /// Forgets a host that the infector is off, and what feeding on it had begun.
    /// </summary>
    protected virtual void EndFeeding(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        if (entity.Comp.Host != hostUid)
            return;

        entity.Comp.Host = null;
        entity.Comp.NextBite = GameTiming.CurTime + entity.Comp.LatchCooldown;
        if (!TerminatingOrDeleted(entity))
            Dirty(entity);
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
}
