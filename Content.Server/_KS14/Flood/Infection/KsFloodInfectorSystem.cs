using Content.Shared.Mobs.Components;
using System.Collections.Generic;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Npc;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Actions.Components;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Jittering;
using Content.Shared.Mobs;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Latches infectors onto bodies, and has them feed until the host can be converted.
/// </summary>
public sealed partial class KsFloodInfectorSystem : KsSharedFloodInfectorSystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodConversionSystem _conversionSystem = default!;
    [Dependency] private KsFloodReleaseSystem _releaseSystem = default!;
    [Dependency] private KsFloodSwarmSystem _swarmSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<ActionComponent> _actionQuery = default!;
    [Dependency] private EntityQuery<KsFloodInfectorComponent> _infectorQuery = default!;

    private readonly HashSet<Entity<MobStateComponent>> _corpseCandidates = new();

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// Outlasts <see cref="UpdateInterval"/>, so that a corpse jitters without a break.
    /// </summary>
    private static readonly TimeSpan JitterTime = UpdateInterval + TimeSpan.FromSeconds(0.1);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (GameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = GameTiming.CurTime + UpdateInterval;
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

    #region Events

    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<KsFloodInfectorComponent> entity, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || EntityManager.IsQueuedForDeletion(entity.Owner))
            return;

        Detach(entity);
        _swarmSystem.SpawnRemains(entity.Owner);
        _releaseSystem.ReleaseSpores(entity.Owner);
        QueueDel(entity.Owner);
    }

    // Reset immediately, even when revival and death occur within one update.
    [SubscribeLocalEvent]
    private void OnHostMobStateChanged(Entity<KsFloodHostComponent> entity, ref MobStateChangedEvent args)
    {
        if (_infectorQuery.TryComp(entity.Comp.Infector, out var infectorComponent) && infectorComponent.Host == entity.Owner &&
            IsLatchedTo(entity.Comp.Infector, entity.Owner))
            StartFeeding((entity.Comp.Infector, infectorComponent), entity, args.NewMobState == MobState.Dead);
    }

    [SubscribeLocalEvent]
    private void OnUnbuckled(Entity<KsFloodInfectorComponent> entity, ref UnbuckledEvent args)
    {
        if (entity.Comp.Host != args.Strap.Owner)
            return;

        entity.Comp.Host = null;
        entity.Comp.ConvertAt = null;
        entity.Comp.NextBite = GameTiming.CurTime + entity.Comp.LatchCooldown;
        Dirty(entity);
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
        entity.Comp.NextBite = GameTiming.CurTime + entity.Comp.LatchCooldown;
        Dirty(entity);
        return true;
    }

    /// <summary>
    /// Has an autonomous infector use whatever is in reach: a fallen combat form, a corpse, or another swarm.
    /// Controlled infectors choose their own victim.
    /// </summary>
    private void SeekHost(Entity<KsFloodInfectorComponent> entity)
    {
        if (GameTiming.CurTime < entity.Comp.NextBite || !CanAct(entity) || !_formSystem.IsAutonomous(entity) ||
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
        _corpseCandidates.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(entity).Coordinates, entity.Comp.CorpseSearchRange, _corpseCandidates);
        foreach (var (corpseUid, _) in _corpseCandidates)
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

        if (GameTiming.CurTime >= entity.Comp.NextBite)
            Bite(entity, hostUid, isDead);

        if (!isDead || entity.Comp.ConvertAt is not { } convertAt || GameTiming.CurTime < convertAt ||
            !_conversionSystem.CanConvert(hostUid))
            return;

        Detach(entity);
        _conversionSystem.Convert(entity, hostUid);
    }

    private void Bite(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid, bool isDead)
    {
        entity.Comp.NextBite = GameTiming.CurTime + entity.Comp.BiteInterval;
        Dirty(entity);
        _audioSystem.PlayPvs(entity.Comp.BiteSound, hostUid);
        if (!isDead)
            _damageableSystem.TryChangeDamage(hostUid, entity.Comp.BiteDamage, origin: entity);
    }

    /// <inheritdoc/>
    protected override bool TryLatch(Entity<KsFloodInfectorComponent> entity, EntityUid targetUid)
    {
        if (!CanLatch(entity, targetUid))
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

        entity.Comp.NextBite = GameTiming.CurTime + entity.Comp.BiteInterval;
        entity.Comp.ConvertAt = isDead ? GameTiming.CurTime + entity.Comp.ConversionTime : null;
        Dirty(entity);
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
        Dirty(entity);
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
