using Content.Server._KS14.Flood.Carrier;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Swarm;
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
using Content.Shared.StatusEffect;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Latches infectors onto bodies, and has them feed until the host can be converted.
/// </summary>
public sealed partial class KsFloodInfectorSystem : KsSharedFloodInfectorSystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private KsFloodConversionSystem _conversionSystem = default!;
    [Dependency] private KsFloodReleaseSystem _releaseSystem = default!;
    [Dependency] private KsFloodSwarmSystem _swarmSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private StatusEffectsSystem _statusEffectsSystem = default!;
    [Dependency] private EntityQuery<ActionComponent> _actionQuery = default!;
    [Dependency] private EntityQuery<KsFloodInfectorComponent> _infectorQuery = default!;

    private static readonly ProtoId<StatusEffectPrototype> JitterEffect = "Jitter";

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsFloodInfectorComponent>();
        while (query.MoveNext(out var uid, out var infectorComponent))
        {
            if (infectorComponent.Host is { } hostUid && _formSystem.IsLiving(uid))
                Feed((uid, infectorComponent), hostUid);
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
        StopConverting(entity, args.Strap.Owner);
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
        {
            StopConverting(entity, hostUid);
            ClearHost(hostUid, entity);
        }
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
    public override bool TryReanimate(Entity<KsFloodInfectorComponent> entity)
    {
        if (!_formSystem.CanAct(entity) || !_conversionSystem.TryReanimate(entity))
            return false;

        // What is left of a swarm pauses as it does after letting go of a host.
        entity.Comp.NextBite = GameTiming.CurTime + entity.Comp.LatchCooldown;
        Dirty(entity);
        return true;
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
        if (GameTiming.CurTime >= entity.Comp.NextBite)
            Bite(entity, hostUid, isDead);

        if (!isDead || entity.Comp.ConvertAt is not { } convertAt || GameTiming.CurTime < convertAt)
            return;

        if (!_conversionSystem.CanConvert(hostUid))
        {
            HoldConversion(entity);
            return;
        }

        Detach(entity);
        _conversionSystem.Convert(entity, hostUid);
    }

    /// <summary>
    /// The hive has no room for another form. An autonomous infector goes to find something better to do, and a
    /// player is told once that they may.
    /// </summary>
    private void HoldConversion(Entity<KsFloodInfectorComponent> entity)
    {
        if (_formSystem.IsAutonomous(entity))
        {
            Detach(entity);
            return;
        }

        if (entity.Comp.ToldHiveFull)
            return;

        entity.Comp.ToldHiveFull = true;
        _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-conversion-held"));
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
    public override bool TryLatch(Entity<KsFloodInfectorComponent> entity, EntityUid targetUid)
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
        entity.Comp.NextBite = GameTiming.CurTime + entity.Comp.BiteInterval;
        StartFeeding(entity, (targetUid, hostComponent), MobStateSystem.IsDead(targetUid));
        return true;
    }

    /// <summary>
    /// Starts over on a host that was just latched onto, or whose state changed: a corpse is converted, and a host
    /// that is up gets to resist.
    /// </summary>
    private void StartFeeding(Entity<KsFloodInfectorComponent> entity, Entity<KsFloodHostComponent> host, bool isDead)
    {
        if (MobStateSystem.IsAlive(host) && host.Comp.ResistAction == null)
        {
            host.Comp.ResistAction = ActionsSystem.AddAction(host, entity.Comp.ResistAction);
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-latched"), host, host);
        }

        StopConverting(entity, host);
        if (isDead)
        {
            entity.Comp.ConvertAt = GameTiming.CurTime + entity.Comp.ConversionTime;
            _jitteringSystem.DoJitter(host, entity.Comp.ConversionTime, refresh: true,
                entity.Comp.ConversionJitterAmplitude, entity.Comp.ConversionJitterFrequency);
        }

        Dirty(entity);
    }

    private void StopConverting(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        entity.Comp.ToldHiveFull = false;
        if (entity.Comp.ConvertAt == null)
            return;

        entity.Comp.ConvertAt = null;
        if (!TerminatingOrDeleted(hostUid))
            _statusEffectsSystem.TryRemoveStatusEffect(hostUid, JitterEffect);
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
        StopConverting(entity, hostUid);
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
