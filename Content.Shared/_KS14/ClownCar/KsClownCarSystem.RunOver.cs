using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared.Mobs.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Shared._KS14.ClownCar;

public sealed partial class KsClownCarSystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;

    private readonly List<(EntityUid Mob, EntityUid Hull)> _underHullReleases = new();
    private readonly HashSet<Entity<MobStateComponent>> _sleepingMobCandidates = new();

    /// <summary>
    ///     A clown car that is stopped, driverless or gone no longer pins mobs under it. Collected first so the
    ///         under-hull components can be mutated safely after the query.
    /// </summary>
    private void UpdateUnderHullRelease()
    {
        // Whether the car has stopped is the server's to say; its state removes the marker on clients.
        if (_netManager.IsClient)
            return;

        _underHullReleases.Clear();
        var query = EntityQueryEnumerator<KsCrewVehicleUnderHullComponent>();
        while (query.MoveNext(out var mobUid, out var underHull))
        {
            if (underHull.LifeStage > ComponentLifeStage.Running)
                continue;

            foreach (var hullUid in underHull.Hulls)
            {
                if (IsStoppedClownCar(hullUid))
                    _underHullReleases.Add((mobUid, hullUid));
            }
        }

        foreach (var (mobUid, hullUid) in _underHullReleases)
            _runOverSystem.ReleaseHull(mobUid, hullUid);
    }

    private bool IsStoppedClownCar(EntityUid hullUid)
    {
        if (TerminatingOrDeleted(hullUid) || EntityManager.IsQueuedForDeletion(hullUid))
            return true;
        if (!HasComp<KsClownCarComponent>(hullUid))
            return false;

        if (_vehicleQuery.CompOrNull(hullUid)?.Operator is null)
            return true;
        if (!TryComp<KsCrewVehicleRunOverComponent>(hullUid, out var runOver))
            return true;

        return !TryComp<PhysicsComponent>(hullUid, out var physics) ||
               physics.LinearVelocity.Length() < runOver.MinSpeed;
    }

    /// <summary>
    ///     Dead mobs sleep with <c>CollisionWake</c>, which takes their collision away, so the contact fixture never
    ///         reports them. Find any the driven car is passing over and give them the same smush a downed mob gets.
    /// </summary>
    private void UpdateSleepingMobSmush()
    {
        var query = EntityQueryEnumerator<KsClownCarComponent, KsCrewVehicleRunOverComponent, FixturesComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out var car, out var runOver, out var fixtures, out var physics))
        {
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
                continue;
            if (_vehicleQuery.CompOrNull(uid)?.Operator is not { } driver)
                continue;
            if (_netManager.IsClient && _playerManager.LocalEntity != driver)
                continue;
            if (!fixtures.Fixtures.TryGetValue(runOver.Fixture, out var contactFixture))
                continue;

            var (worldPosition, worldRotation) = _transformSystem.GetWorldPositionRotation(uid);
            var shapeTransform = new Robust.Shared.Physics.Transform(worldPosition, worldRotation);
            _sleepingMobCandidates.Clear();
            _entityLookupSystem.GetEntitiesIntersecting(
                Transform(uid).MapID,
                contactFixture.Shape,
                shapeTransform,
                _sleepingMobCandidates,
                flags: LookupFlags.Uncontained);

            var carEntity = (uid, car);
            foreach (var (mobUid, _) in _sleepingMobCandidates)
            {
                if (TerminatingOrDeleted(mobUid) || mobUid == driver ||
                    IsOccupant(carEntity, mobUid) ||
                    _runOverSystem.IsUnder(mobUid, uid) ||
                    _runOverSystem.IsStruck(mobUid))
                {
                    continue;
                }

                // Awake, colliding mobs are handled by the contact callback; only collision-less sleepers are ours.
                if (!TryComp<PhysicsComponent>(mobUid, out var mobBody) || mobBody.CanCollide)
                    continue;

                if (_runOverSystem.ClosingSpeed(uid, physics, mobUid) < runOver.MinSpeed)
                    continue;

                if (!_runOverSystem.AddUnderHull(mobUid, uid))
                    continue;

                HandleRunOverHit(carEntity, mobUid, driver);
            }
        }
    }
}
