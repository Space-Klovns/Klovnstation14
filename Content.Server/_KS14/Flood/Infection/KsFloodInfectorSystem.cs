using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Npc;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions.Components;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Jittering;
using Content.Shared.Mech.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Latches infectors onto bodies, and has them feed until the host can be converted.
/// </summary>
public sealed partial class KsFloodInfectorSystem : KsSharedFloodInfectorSystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFloodConversionSystem _conversionSystem = default!;
    [Dependency] private KsFloodReleaseSystem _releaseSystem = default!;
    [Dependency] private KsFloodSwarmSystem _swarmSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<ActionComponent> _actionQuery = default!;
    [Dependency] private EntityQuery<BloodstreamComponent> _bloodstreamQuery = default!;
    [Dependency] private EntityQuery<BodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;
    [Dependency] private EntityQuery<KsFloodInfectorComponent> _infectorQuery = default!;
    [Dependency] private EntityQuery<MechComponent> _mechQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<SiliconLawBoundComponent> _siliconQuery = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// Outlasts <see cref="UpdateInterval"/>, so that a corpse jitters without a break.
    /// </summary>
    private static readonly TimeSpan JitterTime = UpdateInterval + TimeSpan.FromSeconds(0.1);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        var query = EntityQueryEnumerator<KsFloodInfectorComponent>();
        while (query.MoveNext(out var uid, out var infectorComponent))
        {
            if (EntityManager.IsQueuedForDeletion(uid) || !MobStateSystem.IsAlive(uid))
                continue;

            if (infectorComponent.Host is { } hostUid)
                Feed((uid, infectorComponent), hostUid);
            else
                SeekHost((uid, infectorComponent));
        }
    }

    /// <summary>
    /// Whether an infector is alive and free to move and interact. What it does by itself bypasses the action
    /// dispatcher, but must obey the same restrictions.
    /// </summary>
    public bool CanAct(EntityUid uid)
        => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
           MobStateSystem.IsAlive(uid) && !BuckleSystem.IsBuckled(uid) &&
           !_containerSystem.IsEntityOrParentInContainer(uid) && _actionBlockerSystem.CanInteract(uid, null);

    /// <summary>
    /// Whether an infector could latch onto a corpse. Shared by the planner and the latch itself, so that they agree
    /// about which corpses are available.
    /// </summary>
    public bool IsAvailableCorpse(EntityUid uid)
        => IsAvailableHost(uid) && MobStateSystem.IsDead(uid);

    private bool IsAvailableHost(EntityUid uid)
        => CanBeHost(uid) && !StrapQuery.HasComp(uid) && !HostQuery.HasComp(uid);

    private bool CanBeHost(EntityUid uid)
        => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
           _mobStateQuery.HasComp(uid) && _bodyQuery.HasComp(uid) && _bloodstreamQuery.HasComp(uid) &&
           !_siliconQuery.HasComp(uid) && !_mechQuery.HasComp(uid) && !_formQuery.HasComp(uid) &&
           !_containerSystem.IsEntityOrParentInContainer(uid);

    #region Events

    // By-value class events cannot use Entity<T> handlers (RA0054).
    [SubscribeLocalEvent]
    private void OnMeleeHit(EntityUid uid, KsFloodInfectorComponent component, MeleeHitEvent args)
    {
        if (!args.IsHit || args.Handled || args.User != uid || args.HitEntities.Count == 0 ||
            !MobStateSystem.IsAlive(uid) || EntityManager.IsQueuedForDeletion(uid))
            return;

        if (component.Host != null)
        {
            args.Handled = true;
            return;
        }

        foreach (var targetUid in args.HitEntities)
        {
            if (!TryLatch((uid, component), targetUid))
                continue;

            args.Handled = true;
            return;
        }
    }

    [SubscribeLocalEvent]
    private void OnMobStateChanged(EntityUid uid, KsFloodInfectorComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || EntityManager.IsQueuedForDeletion(uid))
            return;

        Detach((uid, component));
        _swarmSystem.SpawnRemains(uid);
        _releaseSystem.ReleaseSpores(uid);
        QueueDel(uid);
    }

    // Reset immediately, even when revival and death occur within one update.
    [SubscribeLocalEvent]
    private void OnHostMobStateChanged(EntityUid uid, KsFloodHostComponent component, MobStateChangedEvent args)
    {
        if (_infectorQuery.TryComp(component.Infector, out var infectorComponent) && infectorComponent.Host == uid &&
            IsLatchedTo(component.Infector, uid))
            StartFeeding((component.Infector, infectorComponent), (uid, component), args.NewMobState == MobState.Dead);
    }

    [SubscribeLocalEvent]
    private void OnUnbuckled(Entity<KsFloodInfectorComponent> entity, ref UnbuckledEvent args)
    {
        if (entity.Comp.Host != args.Strap.Owner)
            return;

        entity.Comp.Host = null;
        entity.Comp.ConvertAt = null;
        entity.Comp.NextBite = _gameTiming.CurTime + entity.Comp.LatchCooldown;
        ClearHost(args.Strap.Owner, entity);
    }

    // Losing the component, and not only the entity, must release the host. The buckle system owns terminating
    // transforms.
    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsFloodInfectorComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.Host is not { } hostUid)
            return;

        if (TerminatingOrDeleted(entity))
            ClearHost(hostUid, entity);
        else
            Detach(entity);
    }

    // Admin removal of the host component must also remove the temporary strap and action. Termination is already
    // handled by SharedBuckleSystem.
    [SubscribeLocalEvent]
    private void OnHostShutdown(Entity<KsFloodHostComponent> entity, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(entity))
            return;

        RemoveResistAction(entity);
        if (_infectorQuery.TryComp(entity.Comp.Infector, out var infectorComponent) &&
            infectorComponent.Host == entity.Owner)
            Detach((entity.Comp.Infector, infectorComponent));

        if (StrapQuery.TryComp(entity, out var strapComponent) &&
            strapComponent.LifeStage < ComponentLifeStage.Stopping)
            RemCompDeferred<StrapComponent>(entity);
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFloodInfectorComponent> entity, ref ExaminedEvent args)
    {
        if (entity.Comp.Host is not { } hostUid || TerminatingOrDeleted(hostUid) || !BuckleSystem.IsBuckled(entity))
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
        if (TerminatingOrDeleted(entity.Comp.Infector) || !BuckleSystem.IsBuckled(entity.Comp.Infector))
            return;

        using (args.PushKsGroup(nameof(KsFloodHostComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString(MobStateSystem.IsDead(entity)
                ? "ks-flood-examine-host-dead"
                : "ks-flood-examine-host-living"));
        }
    }

    #endregion

    /// <inheritdoc/>
    protected override bool TryReanimate(Entity<KsFloodInfectorComponent> entity)
    {
        if (!CanAct(entity) || !_conversionSystem.TryReanimate(entity))
            return false;

        // What is left of a swarm pauses as it does after letting go of a host.
        entity.Comp.NextBite = _gameTiming.CurTime + entity.Comp.LatchCooldown;
        return true;
    }

    /// <summary>
    /// Has an autonomous infector use whatever is in reach: a fallen combat form, a corpse, or another swarm.
    /// Controlled infectors choose their own victim.
    /// </summary>
    private void SeekHost(Entity<KsFloodInfectorComponent> entity)
    {
        if (_gameTiming.CurTime < entity.Comp.NextBite || !CanAct(entity) || !_formSystem.IsAutonomous(entity) ||
            TryReanimate(entity))
            return;

        // Pursue the hive assignment before trying any other nearby corpse.
        if (_coordinationSystem.TryGetAssignedCorpse(entity, out var assignedUid) &&
            _coordinationSystem.CanSeekCorpseFor(entity, assignedUid))
        {
            TryLatch(entity, assignedUid);
            return;
        }

        // Hostile HTN targets living mobs. Seek unclaimed corpses separately.
        foreach (var corpseUid in _entityLookupSystem.GetEntitiesInRange(Transform(entity).Coordinates, entity.Comp.CorpseSearchRange))
        {
            if (_coordinationSystem.CanSeekCorpseFor(entity, corpseUid) && TryLatch(entity, corpseUid))
                return;
        }

        _swarmSystem.TryMerge(entity.Owner);
    }

    private void Feed(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        if (!CanBeHost(hostUid) || !IsLatchedTo(entity, hostUid) ||
            !HostQuery.TryComp(hostUid, out var hostComponent) || hostComponent.Infector != entity.Owner)
        {
            Detach(entity);
            return;
        }

        var isDead = MobStateSystem.IsDead(hostUid);
        if (isDead)
        {
            _jitteringSystem.DoJitter(hostUid, JitterTime, refresh: true,
                entity.Comp.ConversionJitterAmplitude, entity.Comp.ConversionJitterFrequency);
        }

        if (_gameTiming.CurTime >= entity.Comp.NextBite)
            Bite(entity, hostUid, isDead);

        if (!isDead || entity.Comp.ConvertAt is not { } convertAt || _gameTiming.CurTime < convertAt ||
            !_conversionSystem.CanConvert(hostUid))
            return;

        Detach(entity);
        _conversionSystem.Convert(entity, hostUid);
    }

    private void Bite(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid, bool isDead)
    {
        entity.Comp.NextBite = _gameTiming.CurTime + entity.Comp.BiteInterval;
        _audioSystem.PlayPvs(entity.Comp.BiteSound, hostUid);
        if (!isDead)
            _damageableSystem.TryChangeDamage(hostUid, entity.Comp.BiteDamage, origin: entity);
    }

    private bool TryLatch(Entity<KsFloodInfectorComponent> entity, EntityUid targetUid)
    {
        if (_gameTiming.CurTime < entity.Comp.NextBite || !CanAct(entity) || !IsAvailableHost(targetUid) ||
            !_interactionSystem.InRangeUnobstructed(entity.Owner, targetUid, entity.Comp.LatchRange))
            return false;

        var hostComponent = EnsureComp<KsFloodHostComponent>(targetUid);
        hostComponent.Infector = entity;
        Dirty(targetUid, hostComponent);
        EnsureComp<StrapComponent>(targetUid);
        if (!BuckleSystem.TryBuckle(entity.Owner, null, targetUid, popup: false))
        {
            ClearHost(targetUid, entity);
            return false;
        }

        entity.Comp.Host = targetUid;
        StartFeeding(entity, (targetUid, hostComponent), MobStateSystem.IsDead(targetUid));
        return true;
    }

    /// <summary>
    /// Starts over on a host that was just latched onto, or that died or revived: a corpse is converted, a living
    /// host gets to resist.
    /// </summary>
    private void StartFeeding(Entity<KsFloodInfectorComponent> entity, Entity<KsFloodHostComponent> host, bool isDead)
    {
        if (!isDead && host.Comp.ResistAction == null)
        {
            host.Comp.ResistAction = ActionsSystem.AddAction(host, entity.Comp.ResistAction);
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-latched"), host, host);
        }

        entity.Comp.NextBite = _gameTiming.CurTime + entity.Comp.BiteInterval;
        entity.Comp.ConvertAt = isDead ? _gameTiming.CurTime + entity.Comp.ConversionTime : null;
    }

    private void Detach(Entity<KsFloodInfectorComponent> entity)
    {
        if (entity.Comp.Host is not { } hostUid)
            return;

        if (IsLatchedTo(entity, hostUid))
            BuckleSystem.Unbuckle(entity.Owner, null);
        if (entity.Comp.Host != null)
            ClearHost(hostUid, entity);
        entity.Comp.Host = null;
        entity.Comp.ConvertAt = null;
    }

    private void ClearHost(EntityUid hostUid, EntityUid infectorUid)
    {
        if (TerminatingOrDeleted(hostUid) || !HostQuery.TryComp(hostUid, out var hostComponent) ||
            hostComponent.Infector != infectorUid || hostComponent.LifeStage >= ComponentLifeStage.Stopping)
            return;

        RemoveResistAction((hostUid, hostComponent));
        RemCompDeferred<KsFloodHostComponent>(hostUid);
        RemCompDeferred<StrapComponent>(hostUid);
    }

    private void RemoveResistAction(Entity<KsFloodHostComponent> entity)
    {
        if (entity.Comp.ResistAction is not { } actionUid)
            return;

        entity.Comp.ResistAction = null;
        if (_actionQuery.TryComp(actionUid, out var actionComponent) && actionComponent.AttachedEntity == entity.Owner)
            ActionsSystem.RemoveAction(entity.Owner, actionUid);
    }
}
