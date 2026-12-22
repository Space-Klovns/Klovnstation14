using Content.Server._KS14.Flood.Carrier;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Swarm;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Mobs;
using Content.Shared.Popups;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Latches infectors onto bodies, and has them feed until the host can be converted.
/// </summary>
public sealed partial class KsFloodInfectorSystem : KsSharedFloodInfectorSystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private KsFloodConversionSystem _conversionSystem = default!;
    [Dependency] private KsFloodInfectionEffectsSystem _infectionEffectsSystem = default!;
    [Dependency] private KsFloodReleaseSystem _releaseSystem = default!;
    [Dependency] private KsFloodSwarmSystem _swarmSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<KsFloodInfectorComponent> _infectorQuery = default!;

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
            LatchSystem.IsLatchedTo(entity.Comp.Infector, entity.Owner))
            StartFeeding((entity.Comp.Infector, infectorComponent), entity, args.NewMobState == MobState.Dead);
    }

    // Losing the component, and not only the entity, must release the host.
    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsFloodInfectorComponent> entity, ref ComponentShutdown args)
        => Detach(entity);

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFloodInfectorComponent> entity, ref ExaminedEvent args)
    {
        if (entity.Comp.Host is not { } hostUid || TerminatingOrDeleted(hostUid) || !LatchSystem.IsLatched(entity))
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
        if (!CanBeHost(hostUid) || !LatchSystem.IsLatchedTo(entity, hostUid) ||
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
        _infectionEffectsSystem.PlayConverted(entity, hostUid);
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
        if (isDead)
        {
            // The bites of a conversion do nothing but tell how far along it is.
            var progress = GetConversionProgress(entity);
            entity.Comp.NextBite = GameTiming.CurTime +
                                   entity.Comp.BiteInterval * MathHelper.Lerp(1f, entity.Comp.ConversionBiteIntervalScale, progress);
            _infectionEffectsSystem.PlayConversionBite(entity, hostUid, progress);
        }
        else
        {
            entity.Comp.NextBite = GameTiming.CurTime + entity.Comp.BiteInterval;
            _infectionEffectsSystem.PlayLivingBite(entity, hostUid);
            _damageableSystem.TryChangeDamage(hostUid, entity.Comp.BiteDamage, origin: entity);
        }

        Dirty(entity);
    }

    /// <summary>
    /// How far along the conversion of the host is, from 0 to 1.
    /// </summary>
    private float GetConversionProgress(Entity<KsFloodInfectorComponent> entity)
        => entity.Comp.ConvertAt is { } convertAt
            ? Math.Clamp(1f - (float)((convertAt - GameTiming.CurTime) / entity.Comp.ConversionTime), 0f, 1f)
            : 0f;

    /// <inheritdoc/>
    protected override void OnLatched(Entity<KsFloodInfectorComponent> entity, Entity<KsFloodHostComponent> host)
        => StartFeeding(entity, host, MobStateSystem.IsDead(host));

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
            _infectionEffectsSystem.JitterCorpse(entity, host, progress: 0f);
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
            _infectionEffectsSystem.StopJitter(hostUid);
    }

    /// <inheritdoc/>
    protected override void EndFeeding(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        if (entity.Comp.Host != hostUid)
            return;

        base.EndFeeding(entity, hostUid);
        StopConverting(entity, hostUid);
        if (!TerminatingOrDeleted(hostUid) && HostQuery.TryComp(hostUid, out var hostComponent) &&
            hostComponent.Infector == entity.Owner)
            RemoveResistAction((hostUid, hostComponent));
    }

    private void Detach(Entity<KsFloodInfectorComponent> entity)
    {
        if (entity.Comp.Host is not { } hostUid)
            return;

        LatchSystem.Detach(entity);

        // An infector that is losing its component, or was off already, does not hear of it.
        EndFeeding(entity, hostUid);
    }
}
