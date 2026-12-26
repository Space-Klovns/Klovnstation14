using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Minigames.TemporaryBody;
using Content.Server.Polymorph.Components;
using Content.Shared._KS14.GameTicking;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Polymorph;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._KS14.GhostRespawn;

/*
    When the timer starts and stops. A body is a player's while their mind is in it, whether or not they are connected or
        out of it as a ghost that may return.

    It starts when they lose their body without going straight into another living one, and belongs to the body lost.
    It stops when that body is alive and theirs: revived, or given back to them. Also in a new character.
        Not in the lobby: whoever only observes from there needs a timer to ever respawn.
    What becomes of any other body, theirs or not, leaves a running timer alone.
*/
public sealed partial class GhostRespawnSystem
{
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;
    [Dependency] private EntityQuery<KsTemporaryBodyComponent> _temporaryBodyQuery = default!;
    [Dependency] private EntityQuery<MindComponent> _mindQuery = default!;
    [Dependency] private EntityQuery<MindContainerComponent> _mindContainerQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<PolymorphedEntityComponent> _polymorphedQuery = default!;

    [SubscribeLocalEvent]
    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        if (!IsBody(args.Target) || !TryGetPlayerOf(args.Target, out var userId))
            return;

        if (args.NewMobState == MobState.Dead)
            StartRespawnTimer(userId.Value, args.Target);
        else
            ClearTimerIfRegained(userId.Value, args.Target);
    }

    /// <summary>
    ///     The mind left a body for good, its player there or not.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMindGotRemoved(Entity<MindComponent> entity, ref MindGotRemovedEvent args)
    {
        if (entity.Comp.UserId is { } userId)
            OnBodyLeft(userId, args.Container.Owner, args.TransferEntity);
    }

    /// <summary>
    ///     The player left a body that may still be theirs, such as to visit a ghost. After a dropped connection their
    ///         mind is still in it, so they have gone nowhere.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        var userId = args.Player.UserId;
        _mindSystem.TryGetMind(userId, out _, out var mindComponent);
        OnBodyLeft(userId, args.Entity, mindComponent?.CurrentEntity);
    }

    [SubscribeLocalEvent]
    private void OnMindGotAdded(Entity<MindComponent> entity, ref MindGotAddedEvent args)
    {
        if (entity.Comp.UserId is not { } userId)
            return;

        ClearTimerIfRegained(userId, args.Container.Owner);
        ClearTimerIfPassedThrough(userId, args.Container.Owner);
    }

    [SubscribeLocalEvent]
    private void OnPlayerAttached(PlayerAttachedEvent args)
    {
        ClearTimerIfRegained(args.Player.UserId, args.Entity);
    }

    /// <summary>
    ///     A form and the body it is of are one: the timer of one's loss is the other's once the player is in that.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPolymorphed(Entity<MindContainerComponent> entity, ref PolymorphedEvent args)
    {
        if (!TryGetPlayerOf(args.NewEntity, out var userId) ||
            !_pendingRespawns.TryGetValue(userId.Value, out var pending) ||
            pending.BodyUid != args.OldEntity)
        {
            return;
        }

        _pendingRespawns[userId.Value] = pending with { BodyUid = args.NewEntity };
        ClearTimerIfRegained(userId.Value, args.NewEntity);
    }

    /// <summary>
    ///     A new character is a new life, however its player came to it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        ClearRespawnTimer(args.Player.UserId);
    }

    /// <summary>
    ///     Game rules that make the character themselves, as deathmatch does, raise no <see cref="PlayerSpawnCompleteEvent"/>,
    ///         but the player is in it by now.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPlayerLeftLobby(KsPlayerLeftLobbyEvent args)
    {
        if (IsLivingBody(args.PlayerSession.AttachedEntity))
            ClearRespawnTimer(args.PlayerSession.UserId);
    }

    /// <param name="destinationUid">What the player is in now, if anything.</param>
    private void OnBodyLeft(NetUserId userId, EntityUid bodyUid, EntityUid? destinationUid)
    {
        if (!IsBody(bodyUid) || IsLivingBody(destinationUid))
            return;

        // A brain or another giblet is what is left of a body that is about to go. Only a ghost can leave a living one
        //     behind, and that counts if the settings say so.
        var isBodyLost = !IsLivingBody(bodyUid) || destinationUid != null && !_ghostQuery.HasComp(destinationUid);
        if (isBodyLost)
            StartRespawnTimer(userId, bodyUid);
        else if (Settings.AlwaysStartTimer)
            StartRespawnTimer(userId, bodyUid, leftAliveAt: _gameTiming.CurTick);
    }

    /// <summary>
    ///     Stops the player's timer if it is for a living body they left this very tick and they are in another one already:
    ///         they were a ghost only on the way, as whoever a mind swap pushes out of their body is.
    /// </summary>
    private void ClearTimerIfPassedThrough(NetUserId userId, EntityUid bodyUid)
    {
        if (_pendingRespawns.TryGetValue(userId, out var pending) &&
            pending.LeftAliveAt == _gameTiming.CurTick &&
            IsLivingBody(bodyUid))
        {
            ClearRespawnTimer(userId);
        }
    }

    /// <summary>
    ///     Stops the player's timer if <paramref name="bodyUid"/>, which is theirs, is the body it is for, and alive.
    /// </summary>
    private void ClearTimerIfRegained(NetUserId userId, EntityUid bodyUid)
    {
        if (_pendingRespawns.TryGetValue(userId, out var pending) &&
            pending.BodyUid == bodyUid &&
            IsLivingBody(bodyUid))
        {
            ClearRespawnTimer(userId);
        }
    }

    /// <summary>
    ///     The player whose mind is in <paramref name="bodyUid"/>, connected or not. Not one merely visiting it.
    /// </summary>
    private bool TryGetPlayerOf(EntityUid bodyUid, [NotNullWhen(true)] out NetUserId? userId)
    {
        userId = _mindContainerQuery.CompOrNull(bodyUid)?.Mind is { } mindUid
            ? _mindQuery.CompOrNull(mindUid)?.UserId
            : null;

        return userId != null;
    }

    /// <summary>
    ///     Whether being in <paramref name="uid"/> is a life. A temporary body is a game piece, so what becomes of it is
    ///         neither a death nor a revival. Some polymorph forms can't die, only be destroyed.
    /// </summary>
    private bool IsBody(EntityUid uid)
    {
        return (_mobStateQuery.HasComp(uid) || _polymorphedQuery.HasComp(uid)) && !_temporaryBodyQuery.HasComp(uid);
    }

    private bool IsLivingBody([NotNullWhen(true)] EntityUid? uid)
    {
        return uid is { } bodyUid &&
               !TerminatingOrDeleted(bodyUid) &&
               IsBody(bodyUid) &&
               _mobStateQuery.CompOrNull(bodyUid)?.CurrentState != MobState.Dead;
    }
}
