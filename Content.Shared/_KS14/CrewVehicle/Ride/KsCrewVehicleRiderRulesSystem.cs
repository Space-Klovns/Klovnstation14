using Content.Shared._KS14.CrewVehicle.Entry;
using Content.Shared.Gravity;
using Content.Shared.Movement.Events;
using Content.Shared.Pulling.Events;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Physics.Events;

namespace Content.Shared._KS14.CrewVehicle.Ride;

/// <summary>
///     What riding a crew vehicle's hull (<see cref="KsCrewVehicleRideSystem"/>) changes about everything else: riders can't
///         get in or pull their hull, are told of its gravity, walk its deck without any, and can be shot at on it.
/// </summary>
public sealed partial class KsCrewVehicleRiderRulesSystem : EntitySystem
{
    [Dependency] private KsCrewVehicleRideSystem _rideSystem = default!;
    [Dependency] private SharedGravitySystem _gravitySystem = default!;

    [Dependency] private EntityQuery<TargetedProjectileComponent> _targetedProjectileQuery = default!;

    private static readonly LocId ClimbDownFirstMessage = "ks-crew-vehicle-ride-climb-down-first";

    private readonly List<EntityUid> _riders = new();

    [SubscribeLocalEvent]
    private void OnCanEnter(Entity<KsCrewVehicleRideableComponent> hull, ref KsCanEnterCrewVehicleEvent args)
    {
        if (args.Cancelled || !_rideSystem.IsRiderOf(args.User, hull.Owner))
            return;

        args.Cancelled = true;
        args.Message = ClimbDownFirstMessage;
    }

    // A by-value class event: the engine has Entity<T> handlers only for ref events (RA0054).
    [SubscribeLocalEvent]
    private void OnBeingPulledAttempt(EntityUid uid, KsCrewVehicleRideableComponent component, BeingPulledAttemptEvent args)
    {
        if (_rideSystem.IsRiderOf(args.Puller, uid))
            args.Cancel();
    }

    /// <summary>
    ///     Riders are told when the hull moves from grid to grid, or off every grid: their own parent, the hull, stays
    ///         the same, and their gravity is worked out again only on a change of parent.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnHullParentChanged(Entity<KsCrewVehicleRideableComponent> hull, ref EntParentChangedMessage args)
    {
        _riders.Clear();
        _rideSystem.GetRiders(hull.Owner, _riders);
        foreach (var riderUid in _riders)
        {
            _gravitySystem.RefreshWeightless(riderUid);
        }

        _riders.Clear();
    }

    /// <summary>
    ///     A rider stands on the deck: it can walk about it with no gravity, as on a hull drifting in space.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCanWeightlessMove(Entity<KsCrewVehicleRiderComponent> rider, ref CanWeightlessMoveEvent args)
    {
        if (rider.Comp.LifeStage <= ComponentLifeStage.Running)
            args.CanMove = true;
    }

    /// <summary>
    ///     A shot aimed at a rider isn't stopped by the hull it rides; one that isn't hits what it meets.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnHullPreventCollide(Entity<KsCrewVehicleRideableComponent> hull, ref PreventCollideEvent args)
    {
        if (_targetedProjectileQuery.TryComp(args.OtherEntity, out var targetedComponent) &&
            _rideSystem.IsRiderOf(targetedComponent.Target, hull.Owner))
        {
            args.Cancelled = true;
        }
    }
}
