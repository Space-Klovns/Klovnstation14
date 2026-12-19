using System.Numerics;
using Content.Server._KS14.Extraction.Events;
using Content.Server.Pinpointer;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Devices;
using Content.Shared.Interaction;
using Content.Shared.Pinpointer;
using Robust.Shared.Containers;
using Robust.Shared.GameStates;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Devices;

/// <summary>
///     Aims the beacon locator at the nearest live extraction beacon on its own map, null where there is none: in the
///         hub, or after the raid has closed. Upstream's pinpointer keeps no target of its own for this (its component
///         name is unset), so this picks it, of the kind of beacon the locator's mode asks for, on the moment a locator is switched on or a raid opens or closes, and
///         every <see cref="KsRaidPinpointerComponent.RetargetInterval"/> besides, because the nearest beacon changes
///         as the holder walks. It also keeps every locator's list of live beacons, as they go live or dead, from which
///         a client turns the arrow itself (<c>Content.Client</c>'s <c>KsRaidPinpointerSystem</c>); the target and the
///         arrow here stay the server's, for whoever has no client of their own.
/// </summary>
public sealed partial class KsRaidPinpointerSystem : KsSharedRaidPinpointerSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private PinpointerSystem _pinpointerSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private EntityQuery<KsRaidPinpointerComponent> _locatorQuery = default!;
    [Dependency] private EntityQuery<ContainerManagerComponent> _containerManagerQuery = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;

    /// <summary>
    ///     After upstream's toggle, which handles the use: a locator just switched on looks at once.
    /// </summary>
    [SubscribeLocalEvent(after: [typeof(PinpointerSystem)])]
    private void OnActivate(Entity<KsRaidPinpointerComponent> entity, ref ActivateInWorldEvent args)
    {
        entity.Comp.NextRetarget = TimeSpan.Zero;
    }

    /// <summary>
    ///     Only the player carrying the locator is sent where the beacons are.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetStateAttempt(Entity<KsRaidPinpointerComponent> entity, ref ComponentGetStateAttemptEvent args)
    {
        args.Cancelled = args.Player?.AttachedEntity is not { } playerUid || !IsCarriedBy(entity.Owner, playerUid);
    }

    /// <summary>
    ///     Picked up, or moved between hands and pockets, itself or inside whatever holds it (a bag looted off a body):
    ///         sent again, as the one now carrying it may not have had it. Only a player's body can be sent it, so only
    ///         what goes into one counts. Only the entity that moved is inserted, so everything inside it is looked
    ///         through. Broadcast, as the locator itself raises nothing when its bag moves.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnEntityInserted(EntGotInsertedIntoContainerMessage args)
    {
        // Everything inserted anywhere comes here: rejected cheaply first, as there are seldom any locators and only a
        //     player's body sends them to anyone.
        if (Count<KsRaidPinpointerComponent>() == 0 || !IsHeldByPlayer(args.Container.Owner))
            return;

        DirtyLocatorsWithin(args.Entity);
    }

    /// <summary>
    ///     <paramref name="uid"/>, or anything holding it however deep (a player in a locker), is a body a player is in.
    /// </summary>
    private bool IsHeldByPlayer(EntityUid uid)
    {
        while (true)
        {
            if (_actorQuery.HasComp(uid))
                return true;

            if (!_containerSystem.TryGetContainingContainer((uid, null, null), out var container))
                return false;

            uid = container.Owner;
        }
    }

    private void DirtyLocatorsWithin(EntityUid uid)
    {
        if (_locatorQuery.TryComp(uid, out var locatorComponent))
            Dirty(uid, locatorComponent);

        if (!_containerManagerQuery.TryComp(uid, out var containerManagerComponent))
            return;

        foreach (var container in _containerSystem.GetAllContainers(uid, containerManagerComponent))
        {
            foreach (var containedUid in container.ContainedEntities)
            {
                DirtyLocatorsWithin(containedUid);
            }
        }
    }

    /// <summary>
    ///     A player put into a body already carrying a locator: the engine re-sends only the body's own components.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPlayerAttached(PlayerAttachedEvent args)
    {
        var query = EntityQueryEnumerator<KsRaidPinpointerComponent>();
        while (query.MoveNext(out var locatorUid, out var locatorComponent))
        {
            if (IsCarriedBy(locatorUid, args.Entity))
                Dirty(locatorUid, locatorComponent);
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsRaidPinpointerComponent> entity, ref MapInitEvent args)
    {
        SetLiveBeacons(entity, GetLiveBeacons());
    }

    /// <summary>
    ///     A raid's beacons go live or dead together, a handful at a time: the list is made again for each.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnBeaconLiveChanged(ref KsExtractionPointLiveChangedEvent args)
    {
        var liveBeacons = GetLiveBeacons();
        var query = EntityQueryEnumerator<KsRaidPinpointerComponent>();
        while (query.MoveNext(out var locatorUid, out var locatorComponent))
        {
            SetLiveBeacons((locatorUid, locatorComponent), liveBeacons);
        }
    }

    private List<KsRaidLiveBeacon> GetLiveBeacons()
    {
        var liveBeacons = new List<KsRaidLiveBeacon>();
        var query = EntityQueryEnumerator<KsExtractionPointComponent, TransformComponent>();
        while (query.MoveNext(out var pointUid, out var pointComponent, out var pointTransform))
        {
            if (pointComponent.Live)
                liveBeacons.Add(new KsRaidLiveBeacon(_transformSystem.GetMapCoordinates(pointUid, pointTransform), pointComponent.Reliable));
        }

        return liveBeacons;
    }

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        RetargetAllNow();
    }

    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        RetargetAllNow();
    }

    [SubscribeLocalEvent]
    private void OnRaidEnded(ref KsRaidEndedEvent args)
    {
        RetargetAllNow();
    }

    /// <summary>
    ///     The beacons' own state follows the same events, so the look is left to the next update, after they have
    ///         all had it.
    /// </summary>
    private void RetargetAllNow()
    {
        var query = EntityQueryEnumerator<KsRaidPinpointerComponent>();
        while (query.MoveNext(out var pinpointerComponent))
        {
            pinpointerComponent.NextRetarget = TimeSpan.Zero;
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<KsRaidPinpointerComponent, PinpointerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var locatorComponent, out var pinpointerComponent, out var transformComponent))
        {
            if (!pinpointerComponent.IsActive || now < locatorComponent.NextRetarget)
                continue;

            locatorComponent.NextRetarget = now + locatorComponent.RetargetInterval;
            _pinpointerSystem.SetTarget((uid, pinpointerComponent), FindNearestLiveBeacon(transformComponent, locatorComponent.Mode));
        }
    }

    private EntityUid? FindNearestLiveBeacon(TransformComponent locatorTransform, KsRaidPinpointerMode mode)
    {
        var locatorPosition = _transformSystem.GetWorldPosition(locatorTransform);
        EntityUid? nearestUid = null;
        var nearestDistance = float.MaxValue;

        var query = EntityQueryEnumerator<KsExtractionPointComponent, TransformComponent>();
        while (query.MoveNext(out var pointUid, out var pointComponent, out var pointTransform))
        {
            if (!pointComponent.Live || pointTransform.MapID != locatorTransform.MapID || !Matches(mode, pointComponent.Reliable))
                continue;

            var distance = Vector2.DistanceSquared(_transformSystem.GetWorldPosition(pointTransform), locatorPosition);
            if (distance >= nearestDistance)
                continue;

            nearestDistance = distance;
            nearestUid = pointUid;
        }

        return nearestUid;
    }
}
