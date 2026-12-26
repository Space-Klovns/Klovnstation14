using Content.Server._KS14.ChatLine;
using Content.Server._KS14.Flood.Forms;
using Content.Server.Ghost.Roles;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Mind;
using Content.Server.Roles;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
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
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Decides who may lead the hive, and what losing the overseer costs its members until the hive recovers.
/// </summary>
public sealed partial class KsFloodLeadershipSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private KsChatLineSystem _chatLineSystem = default!;
    [Dependency] private MindSystem _mindSystem = default!;
    [Dependency] private RoleSystem _roleSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodSpawnSiteSystem _spawnSiteSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodOutcomeSystem _outcomeSystem = default!;
    [Dependency] private KsFloodSuccessionSystem _successionSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private MovementModStatusSystem _movementModStatusSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private StatusEffectsSystem _statusEffectsSystem = default!;
    [Dependency] private EntityQuery<IntrinsicRadioTransmitterComponent> _radioTransmitterQuery = default!;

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
        // Before the return below: recovery takes the offer away.
        _successionSystem.Refresh();
        if (IsRecovering())
            return;

        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var formComponent))
        {
            if (formComponent.Silenced && _formSystem.IsLiving(uid))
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

        var scoutQuery = EntityQueryEnumerator<KsFloodScoutComponent>();
        while (scoutQuery.MoveNext(out var scoutUid, out _))
        {
            if (scoutUid != claimantUid && !EntityManager.IsQueuedForDeletion(scoutUid))
                return false;
        }

        var overseerQuery = EntityQueryEnumerator<KsFloodOverseerComponent>();
        while (overseerQuery.MoveNext(out var overseerUid, out _))
        {
            if (_formSystem.IsLiving(overseerUid))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Starts the hive's recovery, and makes every living member feel the loss.
    /// </summary>
    public void LoseOverseer()
    {
        var hive = _hiveSystem.StartRecovery();

        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var formComponent))
        {
            // The overseer whose loss this is may still be in the middle of being deleted.
            if (!_formSystem.IsLiving(uid) || TerminatingOrDeleted(uid))
                continue;

            _statusEffectsSystem.TryUpdateStatusEffectDuration(uid, RecoilStatusEffect, hive.Comp.RecoilTime);
            // TellPlayers says why, in a popup of its own that this one would be drawn over.
            SilenceIfRecovering((uid, formComponent), announce: false);
        }

        TellPlayers(hive.Comp);
        _successionSystem.Refresh();
    }

    /// <summary>
    /// Makes sure that every player of the Flood knows the overseer is gone, those waiting as ghosts included.
    /// </summary>
    private void TellPlayers(KsFloodHiveComponent hiveComponent)
    {
        var recipients = Filter.Empty();
        foreach (var session in _playerManager.Sessions)
        {
            if (!IsMember(session))
                continue;

            recipients.AddPlayer(session);
            if (session.AttachedEntity is { } attachedUid && !TerminatingOrDeleted(attachedUid))
            {
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-overseer-dead"), attachedUid, attachedUid,
                    PopupType.LargeCaution);
            }
        }

        _chatLineSystem.Send(recipients, KsPopupMessage.Create("ks-flood-overseer-dead-line"), hiveComponent.OverseerLostColor);
        _audioSystem.PlayGlobal(hiveComponent.OverseerLostSound, recipients, recordReplay: false);
    }

    // The role outlasts the body, and a body may be taken over without it.
    private bool IsMember(ICommonSession session)
        => session.AttachedEntity is { } attachedUid && HasComp<KsFloodFormComponent>(attachedUid) ||
           _mindSystem.TryGetMind(session, out var mindUid, out _) && _roleSystem.MindHasRole<KsFloodRoleComponent>(mindUid);

    /// <summary>
    /// Slows a member and stops it speaking in the chorus until the hive recovers. Does nothing if the hive is not
    /// recovering. A member already silenced is slowed for as long as the recovery now lasts.
    /// </summary>
    /// <param name="entity">The member.</param>
    /// <param name="announce">Whether to tell it that it was cut off.</param>
    public void SilenceIfRecovering(Entity<KsFloodFormComponent> entity, bool announce = true)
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
        if (announce)
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-lost"), entity, entity);
    }

    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<KsFloodFormComponent> entity, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead && HasComp<KsFloodOverseerComponent>(entity))
            LoseOverseer();
    }

    // An overseer gibbed or deleted while alive never dies, and must still cost the hive. One that is already dead
    // has been paid for. Not on shutdown: by then the entity has left its map.
    [SubscribeLocalEvent]
    private void OnTerminating(Entity<KsFloodOverseerComponent> entity, ref EntityTerminatingEvent args)
    {
        // A map being deleted takes its overseer with it, above all in round cleanup, which must not spawn a hive.
        if (_mobStateSystem.IsDead(entity) ||
            Transform(entity).MapUid is not { } mapUid || TerminatingOrDeleted(mapUid))
            return;

        _pendingLostOverseerMaps.Add(mapUid);
    }

    /// <summary>
    /// A constructor may have claimed leadership while the ghost raffle ran. The winner still joins the hive, but
    /// not as a second overseer.
    /// </summary>
    [SubscribeLocalEvent(before: [typeof(GhostRoleSystem)])]
    private void OnTakeScoutRole(Entity<KsFloodScoutRoleComponent> entity, ref TakeGhostRoleEvent args)
    {
        if (!CanLead() && TryComp<GhostRoleMobSpawnerComponent>(entity, out var spawnerComponent))
            spawnerComponent.Prototype = entity.Comp.FollowerPrototype;

        if (entity.Comp.FromRule)
            _outcomeSystem.MarkFromRule();

        // Crew have moved since the spawner was placed, and the ghost role system spawns where it is now.
        _spawnSiteSystem.Reconsider(entity);
    }

    private void Recover(Entity<KsFloodFormComponent> entity)
    {
        _formSystem.SetSilenced(entity, false);
        if (_radioTransmitterQuery.TryComp(entity, out var transmitterComponent))
            transmitterComponent.Channels.Add(ChorusChannel);

        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-recovered"), entity, entity);
    }

    private bool HasLivingForms()
    {
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!TerminatingOrDeleted(uid) && _formSystem.IsLiving(uid))
                return true;
        }

        return false;
    }

    private bool IsRecovering()
        => _gameTiming.CurTime < _hiveSystem.GetState().RecoverAt;
}
