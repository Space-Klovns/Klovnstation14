using Content.Server._KS14.ChatLine;
using Content.Server._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Actions;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Offers leadership to <see cref="KsFloodSuccessorComponent"/> while the hive can take a new overseer. Not
/// predicted: only the server knows the whole hive.
/// </summary>
public sealed partial class KsFloodSuccessionSystem : KsSharedFloodSuccessionSystem
{
    [Dependency] private KsChatLineSystem _chatLineSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    /// <summary>
    /// Grants or takes away the action of every successor whose offer has changed.
    /// </summary>
    public void Refresh()
    {
        var canLead = _leadershipSystem.CanLead();
        var query = EntityQueryEnumerator<KsFloodSuccessorComponent>();
        while (query.MoveNext(out var uid, out var successorComponent))
            Refresh((uid, successorComponent), canLead);
    }

    private void Refresh(Entity<KsFloodSuccessorComponent> entity, bool canLead)
    {
        var offered = canLead && _formSystem.IsLiving(entity);
        if (offered == entity.Comp.Offered)
            return;

        entity.Comp.Offered = offered;
        if (!offered)
        {
            entity.Comp.NotifiedUserId = null;
            _actionsSystem.RemoveAction(entity.Owner, entity.Comp.ActionUid);
            return;
        }

        _actionsSystem.AddAction(entity, ref entity.Comp.ActionUid, entity.Comp.Action);
        if (TryComp<ActorComponent>(entity, out var actorComponent))
            Notify(entity, actorComponent.PlayerSession);
    }

    private void Notify(Entity<KsFloodSuccessorComponent> entity, ICommonSession session)
    {
        if (!entity.Comp.Offered || entity.Comp.NotifiedUserId == session.UserId)
            return;

        entity.Comp.NotifiedUserId = session.UserId;
        _chatLineSystem.Send(Filter.SinglePlayer(session), KsPopupMessage.Create("ks-flood-succession-open"));
        _audioSystem.PlayGlobal(entity.Comp.Sound, session);
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodSuccessorComponent> entity, ref MapInitEvent args)
        => Refresh(entity, _leadershipSystem.CanLead());

    // A player who takes a successor while the offer is open has not heard of it.
    [SubscribeLocalEvent]
    private void OnAttached(Entity<KsFloodSuccessorComponent> entity, ref PlayerAttachedEvent args)
        => Notify(entity, args.Player);
}
