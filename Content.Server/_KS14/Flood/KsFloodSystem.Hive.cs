using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Station.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Ghost.Roles;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Roles.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Radio.Components;
using Content.Shared.Radio;
using Content.Shared.StatusEffectNew;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood;

[RegisterComponent]
public sealed partial class KsFloodOutbreakComponent : Component;

public sealed partial class KsFloodSystem
{
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private MovementModStatusSystem _speed = default!;
    [Dependency] private StatusEffectsSystem _status = default!;

    private static readonly EntProtoId Resist = "KsFloodResist";
    private static readonly EntProtoId Recoil = "KsFloodRecoil";
    private static readonly EntProtoId Severed = "KsFloodSevered";
    private static readonly ProtoId<RadioChannelPrototype> Chorus = "KsFlood";
    private TimeSpan _recoverAt;

    private static readonly EntProtoId Scout = "KsFloodScout";

    private bool CanLead(EntityUid? claimant = null)
    {
        if (_time.CurTime < _recoverAt)
            return false;

        var views = EntityQueryEnumerator<KsFloodViewComponent>();
        while (views.MoveNext(out var uid, out var view))
        {
            if (view.Scouting && uid != claimant && !EntityManager.IsQueuedForDeletion(uid))
                return false;
        }

        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var other, out var form))
        {
            if (form.Form == FloodForm.Overseer && State.IsAlive(other))
                return false;
        }

        return true;
    }

    // A constructor may have claimed leadership while the ghost raffle ran.
    // Keep the winning player in the hive without duplicating the overseer.
    [SubscribeLocalEvent(before: [typeof(GhostRoleSystem)])]
    private void OnOutbreak(Entity<KsFloodOutbreakComponent> ent, ref TakeGhostRoleEvent args)
    {
        if (TryComp<GhostRoleMobSpawnerComponent>(ent.Owner, out var spawner))
            spawner.Prototype = CanLead() ? Scout : Combat;
    }

    private void UpdateScouts(TimeSpan now)
    {
        var views = EntityQueryEnumerator<KsFloodViewComponent>();
        while (views.MoveNext(out var uid, out var view))
        {
            if (!view.Scouting)
                continue;

            if (HasComp<ActorComponent>(uid))
                view.AbandonAt = null;
            else if ((view.AbandonAt ??= now + TimeSpan.FromMinutes(1)) <= now)
                QueueDel(uid);
        }
    }

    protected override bool PlaceOverseer(EntityUid uid)
    {
        if (!HasComp<ActorComponent>(uid) || !_mind.TryGetMind(uid, out var id, out var mind))
            return false;

        if (!CanLead(uid))
        {
            _popup.PopupEntity(KsPopupMessage.Create("ks-flood-reserved"), uid, uid);
            return false;
        }

        var xform = Transform(uid);
        if (xform.GridUid is not { } grid || !HasComp<StationMemberComponent>(grid) ||
            !TryComp<MapGridComponent>(grid, out var map) ||
            !MapSystem.TryGetTileRef(grid, map, xform.Coordinates, out var tile) ||
            tile.Tile.IsEmpty || _turf.IsSpace(tile) || _turf.IsTileBlocked(tile, CollisionGroup.MobMask))
        {
            _popup.PopupEntity(KsPopupMessage.Create("ks-flood-blocked"), uid, uid);
            return false;
        }

        foreach (var other in _lookup.GetEntitiesInRange(xform.Coordinates, 13f))
        {
            if (!HasComp<ActorComponent>(other) || !HasComp<MobStateComponent>(other) ||
                HasComp<KsFloodFormComponent>(other) || State.IsDead(other))
                continue;

            if (Transforms.InRange(xform.Coordinates, Transform(other).Coordinates, 7f) ||
                _interaction.InRangeUnobstructed(uid, other, 13f))
            {
                _popup.PopupEntity(KsPopupMessage.Create("ks-flood-exposed"), uid, uid);
                return false;
            }
        }

        if (!OnCarpet(uid) && !Build(uid, Floor))
        {
            _popup.PopupEntity(KsPopupMessage.Create("ks-flood-blocked"), uid, uid);
            return false;
        }

        var body = SpawnAtPosition(Overseer, MapSystem.GridTileToLocal(grid, map, tile.GridIndices));
        _mind.TransferTo(id, body, mind: mind);
        QueueDel(uid);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnRoundCleanup(RoundRestartCleanupEvent args)
    {
        _outbreakStarted = false;
        _infectedHosts = 0;
        _biomassTiles = _infestationStage = 0;
        _announcedStages.Clear();
        _recoverAt = TimeSpan.Zero;
        _nextUpdate = TimeSpan.Zero;
        _directive = string.Empty;
        _nextReport = _nextDirective = TimeSpan.Zero;
    }

    private void LoseOverseer()
    {
        _recoverAt = _time.CurTime + TimeSpan.FromMinutes(4);
        var forms = EntityQueryEnumerator<KsFloodFormComponent>();
        while (forms.MoveNext(out var uid, out var form))
        {
            if (!State.IsAlive(uid) || EntityManager.IsQueuedForDeletion(uid))
                continue;

            _status.TryUpdateStatusEffectDuration(uid, Recoil, TimeSpan.FromSeconds(10));
            Silence(uid, form);
        }
    }

    private void Silence(EntityUid uid, KsFloodFormComponent form)
    {
        if (form.Silenced || _time.CurTime >= _recoverAt)
            return;

        form.Silenced = true;
        Dirty(uid, form);
        if (TryComp<IntrinsicRadioTransmitterComponent>(uid, out var transmitter))
            transmitter.Channels.Remove(Chorus);

        _speed.TryUpdateMovementSpeedModDuration(uid, Severed, _recoverAt - _time.CurTime, 2f / 3f);
        _popup.PopupEntity(KsPopupMessage.Create("ks-flood-lost"), uid, uid);
    }

    private void Recover(EntityUid uid, KsFloodFormComponent form)
    {
        form.Silenced = false;
        Dirty(uid, form);
        if (TryComp<IntrinsicRadioTransmitterComponent>(uid, out var transmitter))
            transmitter.Channels.Add(Chorus);

        _popup.PopupEntity(KsPopupMessage.Create("ks-flood-recovered"), uid, uid);
    }
}
