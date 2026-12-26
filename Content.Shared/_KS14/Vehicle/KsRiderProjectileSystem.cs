using Content.Shared._KS14.Weapons.Hitscan;
using Content.Shared._Trauma.Projectiles;
using Content.Shared.Vehicle.Components;
using Content.Shared.Vehicle.Systems;
using Robust.Shared.Physics.Events;

namespace Content.Shared._KS14.Vehicle;

/// <summary>
///     Keeps shots from hitting the vehicle they are fired from: a vehicle operator's, which spawn at the operator and
///         so inside whatever they ride, and those of anything else that says it fires from a vehicle
///         (<see cref="KsGetShooterVehicleEvent"/>), such as a gun mounted on a hull.
/// </summary>
public sealed partial class KsRiderProjectileSystem : EntitySystem
{
    [Dependency] private CrewVehicle.Ride.KsCrewVehicleRideSystem _rideSystem = default!;
    [Dependency] private VehicleSystem _vehicleSystem = default!;

    [Dependency] private EntityQuery<ContainerVehicleComponent> _containerVehicleQuery = default!;

    /// <summary>
    ///     The vehicle <paramref name="shooterUid"/> fires from, whose body its shots pass through: the one it operates,
    ///         the hull it rides on, or whatever <see cref="KsGetShooterVehicleEvent"/> answers.
    /// </summary>
    /// <remarks>
    ///     A rider is asked here, not through the event, which NPCs also ask to find whom to shoot back at: a rider is in
    ///         plain sight, not the hull. An operator carried inside their vehicle (a box) fires from inside it: its
    ///         walls are in the way, and their shots hit it as from inside a locker.
    /// </remarks>
    public EntityUid? GetShooterVehicle(EntityUid shooterUid)
    {
        if (_vehicleSystem.GetOperatedVehicleOrNull(shooterUid) is { } operatedUid)
            return _containerVehicleQuery.HasComp(operatedUid) ? null : operatedUid;

        if (_rideSystem.GetRiddenHull(shooterUid) is { } riddenUid)
            return riddenUid;

        var ev = new KsGetShooterVehicleEvent();
        RaiseLocalEvent(shooterUid, ref ev);
        return ev.Vehicle;
    }

    // A hitscan shot also passes the hull ridden by whoever it is aimed at.
    [SubscribeLocalEvent]
    private void OnModifyHitscanTargets(ref KsModifyHitscanTargetsEvent args)
    {
        if (GetShooterVehicle(args.Shooter) is { } vehicleUid)
            args.Results.RemoveAll(hit => hit.HitEntity == vehicleUid);

        var targetUid = args.Target;
        args.Results.RemoveAll(hit => _rideSystem.IsRiderOf(targetUid, hit.HitEntity));
    }

    [SubscribeLocalEvent]
    private void OnPlayerShotProjectile(ref PlayerShotProjectileEvent args)
    {
        if (GetShooterVehicle(args.User) is not { } vehicleUid)
            return;

        SetVehicle(args.Projectile, vehicleUid);
    }

    /// <summary>
    ///     Has <paramref name="projectileUid"/> pass through <paramref name="vehicleUid"/>'s body from here on: a round fired
    ///         from it, or one that has just come out of it.
    /// </summary>
    public void SetVehicle(EntityUid projectileUid, EntityUid vehicleUid)
    {
        var riderProjectileComponent = EnsureComp<KsRiderProjectileComponent>(projectileUid);
        riderProjectileComponent.Vehicle = vehicleUid;
        Dirty(projectileUid, riderProjectileComponent);
    }

    [SubscribeLocalEvent]
    private void OnPreventCollide(Entity<KsRiderProjectileComponent> entity, ref PreventCollideEvent args)
    {
        if (args.OtherEntity == entity.Comp.Vehicle)
            args.Cancelled = true;
    }
}
