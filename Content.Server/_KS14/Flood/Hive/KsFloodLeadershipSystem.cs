using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Overseer;
using Content.Server.Ghost.Roles;
using Content.Server.Ghost.Roles.Components;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Ghost.Roles.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.StatusEffectNew;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Decides who may lead the hive, and what losing the overseer costs its members until the hive recovers.
/// </summary>
public sealed partial class KsFloodLeadershipSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodViewSystem _viewSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private MovementModStatusSystem _movementModStatusSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private StatusEffectsSystem _statusEffectsSystem = default!;
    [Dependency] private EntityQuery<IntrinsicRadioTransmitterComponent> _radioTransmitterQuery = default!;

    private static readonly EntProtoId CombatPrototype = "KsFloodCombat";
    private static readonly EntProtoId ScoutPrototype = "KsFloodScout";
    private static readonly EntProtoId RecoilStatusEffect = "KsFloodRecoil";
    private static readonly EntProtoId SeveredStatusEffect = "KsFloodSevered";
    private static readonly ProtoId<RadioChannelPrototype> ChorusChannel = "KsFlood";
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;
    private readonly HashSet<EntityUid> _pendingLostOverseerMaps = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Entity deletion can be part of a world wipe. Wait until the deletion has finished
        // before doing anything that could spawn a new nullspace hive or status effects.
        if (_pendingLostOverseerMaps.Count != 0)
        {
            var mapSurvived = false;
            foreach (var mapUid in _pendingLostOverseerMaps)
                mapSurvived |= !TerminatingOrDeleted(mapUid);

            _pendingLostOverseerMaps.Clear();
            if (mapSurvived && (_hiveSystem.TryGetHive(out _) || HasLivingForms()))
                LoseOverseer();
        }

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        if (IsRecovering())
            return;

        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var formComponent))
        {
            if (formComponent.Silenced && IsLiving(uid))
                Recover((uid, formComponent));
        }
    }

    /// <summary>
    /// Whether the hive has no overseer, nobody else scouting for a place to become one, and is not recovering.
    /// </summary>
    /// <param name="claimantUid">The scout who is asking, if it is one.</param>
    public bool CanLead(EntityUid? claimantUid = null)
    {
        if (IsRecovering())
            return false;

        var viewQuery = EntityQueryEnumerator<KsFloodViewComponent>();
        while (viewQuery.MoveNext(out var viewUid, out var viewComponent))
        {
            if (viewComponent.Scouting && viewUid != claimantUid && !EntityManager.IsQueuedForDeletion(viewUid))
                return false;
        }

        var formQuery = EntityQueryEnumerator<KsFloodFormComponent>();
        while (formQuery.MoveNext(out var formUid, out var formComponent))
        {
            if (formComponent.Form == KsFloodFormKind.Overseer && _mobStateSystem.IsAlive(formUid))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Starts the hive's recovery, and makes every living member feel the loss.
    /// </summary>
    public void LoseOverseer()
    {
        var hive = _hiveSystem.EnsureHive();
        hive.Comp.RecoverAt = _gameTiming.CurTime + hive.Comp.RecoveryTime;

        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var formComponent))
        {
            // The overseer whose loss this is may still be in the middle of being deleted.
            if (!IsLiving(uid) || TerminatingOrDeleted(uid))
                continue;

            _statusEffectsSystem.TryUpdateStatusEffectDuration(uid, RecoilStatusEffect, hive.Comp.RecoilTime);
            SilenceIfRecovering((uid, formComponent));
        }
    }

    /// <summary>
    /// Slows a member and stops it speaking in the chorus until the hive recovers. Does nothing if the hive is not
    /// recovering. A member already silenced is slowed for as long as the recovery now lasts.
    /// </summary>
    public void SilenceIfRecovering(Entity<KsFloodFormComponent> entity)
    {
        if (!IsRecovering())
            return;

        var state = _hiveSystem.GetState();
        _movementModStatusSystem.TryUpdateMovementSpeedModDuration(
            entity,
            SeveredStatusEffect,
            state.RecoverAt - _gameTiming.CurTime,
            state.SeveredSpeedModifier);

        if (entity.Comp.Silenced)
            return;

        _formSystem.SetSilenced(entity, true);
        if (_radioTransmitterQuery.TryComp(entity, out var transmitterComponent))
            transmitterComponent.Channels.Remove(ChorusChannel);
        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-lost"), entity, entity);
    }

    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<KsFloodFormComponent> entity, ref MobStateChangedEvent args)
    {
        if (entity.Comp.Form != KsFloodFormKind.Overseer || args.NewMobState != MobState.Dead)
            return;

        if (TryComp<KsFloodOverseerComponent>(entity, out var overseerComponent))
            _viewSystem.EndView((entity.Owner, overseerComponent));

        LoseOverseer();
    }

    // An overseer gibbed or deleted while alive never dies, and must still cost the hive. One that is already dead
    // has been paid for. Not on shutdown: by then the entity has left its map.
    [SubscribeLocalEvent]
    private void OnTerminating(Entity<KsFloodFormComponent> entity, ref EntityTerminatingEvent args)
    {
        // A map being deleted takes its overseer with it, above all in round cleanup, which must not spawn a hive.
        if (entity.Comp.Form != KsFloodFormKind.Overseer || _mobStateSystem.IsDead(entity) ||
            Transform(entity).MapUid is not { } mapUid || TerminatingOrDeleted(mapUid))
            return;

        _pendingLostOverseerMaps.Add(mapUid);
    }

    private bool HasLivingForms()
    {
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!TerminatingOrDeleted(uid) && IsLiving(uid))
                return true;
        }

        return false;
    }

    /// <summary>
    /// A constructor may have claimed leadership while the ghost raffle ran. The winner still joins the hive, but
    /// not as a second overseer.
    /// </summary>
    [SubscribeLocalEvent(before: [typeof(GhostRoleSystem)])]
    private void OnTakeOutbreakRole(Entity<KsFloodOutbreakComponent> entity, ref TakeGhostRoleEvent args)
    {
        if (TryComp<GhostRoleMobSpawnerComponent>(entity, out var spawnerComponent))
            spawnerComponent.Prototype = CanLead() ? ScoutPrototype : CombatPrototype;
    }

    private void Recover(Entity<KsFloodFormComponent> entity)
    {
        _formSystem.SetSilenced(entity, false);
        if (_radioTransmitterQuery.TryComp(entity, out var transmitterComponent))
            transmitterComponent.Channels.Add(ChorusChannel);

        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-recovered"), entity, entity);
    }

    private bool IsRecovering()
        => _gameTiming.CurTime < _hiveSystem.GetState().RecoverAt;

    private bool IsLiving(EntityUid uid)
        => _mobStateSystem.IsAlive(uid) && !EntityManager.IsQueuedForDeletion(uid);
}
