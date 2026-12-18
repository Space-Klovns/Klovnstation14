using Content.Server.Ghost.Roles.Components;
using Content.Server.Ghost.Roles;
using Content.Shared.Actions;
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

public sealed partial class KsFloodSystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private MovementModStatusSystem _speed = default!;
    [Dependency] private StatusEffectsSystem _status = default!;

    private static readonly EntProtoId Resist = "KsFloodResist";
    private static readonly EntProtoId Recoil = "KsFloodRecoil";
    private static readonly EntProtoId Severed = "KsFloodSevered";
    private static readonly ProtoId<RadioChannelPrototype> Chorus = "KsFlood";
    private TimeSpan _recoverAt;

    private bool CanLead()
    {
        if (_time.CurTime < _recoverAt)
            return false;

        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var other, out var form))
        {
            if (form.Form == FloodForm.Overseer && _state.IsAlive(other))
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
            spawner.Prototype = CanLead() ? Overseer : Combat;
    }

    [SubscribeLocalEvent]
    private void OnRoundCleanup(RoundRestartCleanupEvent args)
    {
        _outbreakStarted = false;
        _infectedHosts = 0;
        _recoverAt = TimeSpan.Zero;
        _nextUpdate = TimeSpan.Zero;
    }

    [SubscribeLocalEvent]
    private void OnResist(EntityUid uid, KsFloodHostComponent host, KsFloodResistEvent args)
    {
        if (args.Handled || !_state.IsAlive(uid) ||
            !TryComp<KsFloodFormComponent>(host.Infector, out var parasite) || parasite.Host != uid)
            return;

        args.Handled = true;
        Detach((host.Infector, parasite));
    }

    private void LoseOverseer()
    {
        _recoverAt = _time.CurTime + TimeSpan.FromMinutes(4);
        var forms = EntityQueryEnumerator<KsFloodFormComponent>();
        while (forms.MoveNext(out var uid, out var form))
        {
            if (!_state.IsAlive(uid) || EntityManager.IsQueuedForDeletion(uid))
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
        if (TryComp<IntrinsicRadioTransmitterComponent>(uid, out var transmitter))
            transmitter.Channels.Remove(Chorus);

        _speed.TryUpdateMovementSpeedModDuration(uid, Severed, _recoverAt - _time.CurTime, 2f / 3f);
        _popup.PopupEntity(KsPopupMessage.Create("ks-flood-lost"), uid, uid);
    }

    private void Recover(EntityUid uid, KsFloodFormComponent form)
    {
        form.Silenced = false;
        if (TryComp<IntrinsicRadioTransmitterComponent>(uid, out var transmitter))
            transmitter.Channels.Add(Chorus);

        _popup.PopupEntity(KsPopupMessage.Create("ks-flood-recovered"), uid, uid);
    }
}
