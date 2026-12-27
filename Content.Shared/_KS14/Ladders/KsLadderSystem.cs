using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Sprite;
using Content.Shared.Buckle;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Network;

namespace Content.Shared._KS14.Ladders;

/// <summary>
///     Links ladders and moves whoever climbs one to the other end.
/// </summary>
public sealed partial class KsLadderSystem : EntitySystem
{
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private KsSharedSpriteTransitionSystem _spriteTransitionSystem = default!;
    [Dependency] private PullingSystem _pullingSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<KsLadderComponent> _ladderQuery = default!;

    private const string NotLinkedMessage = "ks-ladder-not-linked";
    private const string BuckledMessage = "ks-ladder-buckled";

    /// <summary>
    ///     Links two ladders to each other, unlinking whatever either was linked to before.
    /// </summary>
    public void Link(Entity<KsLadderComponent?> first, Entity<KsLadderComponent?> second)
    {
        if (first.Owner == second.Owner
            || !_ladderQuery.Resolve(first.Owner, ref first.Comp)
            || !_ladderQuery.Resolve(second.Owner, ref second.Comp))
            return;

        Unlink((first.Owner, first.Comp));
        Unlink((second.Owner, second.Comp));

        first.Comp.Linked = second.Owner;
        second.Comp.Linked = first.Owner;
        Dirty(first.Owner, first.Comp);
        Dirty(second.Owner, second.Comp);
    }

    /// <summary>
    ///     Unlinks a ladder, and the ladder at its other end if that one points back.
    /// </summary>
    public void Unlink(Entity<KsLadderComponent> ladder)
    {
        if (ladder.Comp.Linked is not { } linkedUid)
            return;

        ladder.Comp.Linked = null;
        Dirty(ladder);

        if (_ladderQuery.TryComp(linkedUid, out var linkedComponent) && linkedComponent.Linked == ladder.Owner)
        {
            linkedComponent.Linked = null;
            Dirty(linkedUid, linkedComponent);
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsLadderComponent> entity, ref MapInitEvent args)
    {
        if (entity.Comp.Linked != null || entity.Comp.LinkKey is not { } key)
            return;

        // All, not just unpaused: the other end may be on a map that is still paused.
        var query = AllEntityQuery<KsLadderComponent>();
        while (query.MoveNext(out var otherUid, out var otherComponent))
        {
            if (otherUid == entity.Owner || otherComponent.Linked != null || otherComponent.LinkKey != key)
                continue;

            Link(entity.AsNullable(), (otherUid, otherComponent));
            return;
        }
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsLadderComponent> entity, ref ComponentShutdown args)
    {
        Unlink(entity);
    }

    [SubscribeLocalEvent]
    private void OnActivate(Entity<KsLadderComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;
        TryStartClimb(entity, args.User);
    }

    /// <summary>
    ///     Sends <paramref name="user"/> up or down the ladder: at once, or after
    ///         <see cref="KsLadderComponent.UseDelay"/> of standing at it, as a DoAfter.
    /// </summary>
    /// <returns>Whether the climb was made or begun.</returns>
    public bool TryStartClimb(Entity<KsLadderComponent> entity, EntityUid user)
    {
        if (!TryGetDestination(entity, out _))
        {
            ReportNoDestination(entity, user);
            return false;
        }

        if (entity.Comp.UseDelay is not { } delay)
        {
            Climb(entity, user);
            return true;
        }

        var doAfter = new DoAfterArgs(EntityManager, user, delay, new KsLadderClimbDoAfterEvent(), entity, target: entity)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = false,
        };
        return _doAfterSystem.TryStartDoAfter(doAfter);
    }

    [SubscribeLocalEvent]
    private void OnClimbDoAfter(Entity<KsLadderComponent> entity, ref KsLadderClimbDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;
        Climb(entity, args.User);
    }

    /// <summary>
    ///     Where a climb up or down this ladder ends: the linked ladder's position, if that is still a ladder in the world.
    /// </summary>
    public bool TryGetDestination(Entity<KsLadderComponent> ladder, out EntityCoordinates destination)
    {
        destination = default;
        if (ladder.Comp.Linked is not { } linkedUid
            || TerminatingOrDeleted(linkedUid)
            || !_ladderQuery.HasComp(linkedUid))
            return false;

        var linkedTransform = Transform(linkedUid);
        if (linkedTransform.MapID == MapId.Nullspace)
            return false;

        destination = linkedTransform.Coordinates;
        return _transformSystem.IsValid(destination);
    }

    /// <summary>
    ///     Says the ladder leads nowhere, unless only this client can't see where it leads.
    /// </summary>
    /// <remarks>
    ///     With PVS, a client often hasn't been sent the far end (another map or level). Its networked
    ///         <see cref="KsLadderComponent.Linked"/> then still holds a uid, reserved for that net entity but with
    ///         nothing in it, so there is nothing to predict: the server moves the user and the client gets the result.
    /// </remarks>
    private void ReportNoDestination(Entity<KsLadderComponent> ladder, EntityUid user)
    {
        if (_netManager.IsClient && ladder.Comp.Linked != null)
            return;

        _popupSystem.PopupEntity(KsPopupMessage.Create(NotLinkedMessage), ladder, user);
    }

    private void Climb(Entity<KsLadderComponent> ladder, EntityUid user)
    {
        if (!TryGetDestination(ladder, out var destination))
        {
            ReportNoDestination(ladder, user);
            return;
        }

        // As a pull, a strap would be left behind: get off it first, or don't climb.
        if (_buckleSystem.IsBuckled(user) && !_buckleSystem.TryUnbuckle(user, user, popup: false))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(BuckledMessage), ladder, user);
            return;
        }

        // Nobody drags the climber along; whoever is being pulled comes too.
        if (TryComp<PullableComponent>(user, out var userPullable) && userPullable.BeingPulled)
            _pullingSystem.TryStopPull(user, userPullable);

        EntityUid? pulledUid = null;
        if (TryComp<PullerComponent>(user, out var pullerComponent)
            && pullerComponent.Pulling is { } pulling
            && TryComp<PullableComponent>(pulling, out var pulledPullable))
        {
            _pullingSystem.TryStopPull(pulling, pulledPullable);
            pulledUid = pulling;
        }

        MoveThrough(ladder, user, destination);
        if (pulledUid is not { } pulled)
            return;

        MoveThrough(ladder, pulled, destination);
        _pullingSystem.TryStartPull(user, pulled);
    }

    private void MoveThrough(Entity<KsLadderComponent> ladder, EntityUid uid, EntityCoordinates destination)
    {
        var from = _spriteTransitionSystem.GetOrigin(uid);
        _transformSystem.SetCoordinates(uid, destination);
        _spriteTransitionSystem.PlayMove(uid, from, ladder.Comp.Departure, ladder.Comp.Arrival);
    }
}
