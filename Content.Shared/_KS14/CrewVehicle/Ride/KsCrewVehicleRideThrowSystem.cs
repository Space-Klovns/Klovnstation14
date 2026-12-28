using System.Numerics;
using Content.Shared._KS14.CrewVehicle.Smash;
using Robust.Shared.Network;

namespace Content.Shared._KS14.CrewVehicle.Ride;

/// <summary>
///     Throws a crew vehicle's riders (<see cref="KsCrewVehicleRideSystem"/>) off when it crashes: the server's, as the
///         run-over throw is.
/// </summary>
/// <remarks>
///     A crash is found inside a physics callback, where reparenting is unsafe: the throws are queued and done by
///         <see cref="KsCrewVehicleRideController"/> after the step's solve, the same tick.
/// </remarks>
public sealed partial class KsCrewVehicleRideThrowSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private KsCrewVehicleRideSystem _rideSystem = default!;

    [Dependency] private EntityQuery<KsCrewVehicleRiderComponent> _riderQuery = default!;

    private readonly record struct PendingThrow(EntityUid Hull, EntityUid Rider, Vector2 Direction, float Force);

    // Transient: drained each step.
    private readonly List<PendingThrow> _pendingThrows = new();
    private readonly List<EntityUid> _riders = new();

    /// <summary>
    ///     Raised inside the hull's start of contact, after the crash stopped it, so the travel before is the event's.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCrashed(Entity<KsCrewVehicleRideableComponent> hull, ref KsCrewVehicleCrashedEvent args)
    {
        if (!_netManager.IsServer || args.ImpactSpeed < hull.Comp.ThrowOffSpeed)
            return;

        var direction = args.Velocity.LengthSquared() > 0.0001f ? Vector2.Normalize(args.Velocity) : Vector2.Zero;
        var force = args.ImpactSpeed * hull.Comp.ThrowForcePerSpeed;
        _riders.Clear();
        _rideSystem.GetRiders(hull.Owner, _riders);
        foreach (var riderUid in _riders)
        {
            _pendingThrows.Add(new PendingThrow(hull.Owner, riderUid, direction, force));
        }

        _riders.Clear();
    }

    /// <summary>
    ///     Puts down beside the hull, and throws, those a crash threw off this step. Called after the solve by
    ///         <see cref="KsCrewVehicleRideController"/>; through a copy, as a throw may lead to another crash.
    /// </summary>
    public void ProcessThrows()
    {
        if (_pendingThrows.Count == 0)
            return;

        var throws = _pendingThrows.ToArray();
        _pendingThrows.Clear();
        foreach (var pending in throws)
        {
            if (TerminatingOrDeleted(pending.Rider) ||
                !_rideSystem.IsRiderOf(pending.Rider, pending.Hull) ||
                !_riderQuery.TryComp(pending.Rider, out var riderComponent))
            {
                continue;
            }

            // Beside the hull, on a clear spot, as climbing down puts it: left where it stood, it would be inside the
            //      hull's hard body once its climb ends, and be pushed out of it, or wedged. Nowhere clear: where it is.
            Entity<KsCrewVehicleRiderComponent> rider = (pending.Rider, riderComponent);
            _rideSystem.Dismount(rider, _rideSystem.TryGetClimbDownSpot(rider));
            if (pending.Direction == Vector2.Zero)
                continue;

            var ev = new KsCrewVehicleThrowRiderEvent(pending.Hull, pending.Rider, pending.Direction, pending.Force);
            RaiseLocalEvent(ref ev);
        }
    }
}
