#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Tests._KS14.CrewVehicle;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared._KS14.CrewVehicle.CrashLockout;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.CrewVehicle.Smash;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Gravity;
using Content.Shared.Movement.Components;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Vehicle.Components;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     Shared driving-test setup and helpers for the clown car, derived from the car's own prototype values.
/// </summary>
public abstract class KsClownCarDriveTestBase : KsCrewVehicleDriveTestBase
{
    protected readonly EntProtoId _car = "KsClownCar";
    protected readonly EntProtoId _oldBehaviorCar = "KsClownCarOldRunOverTestCar";
    protected readonly EntProtoId _mob = "KsClownCarDriveTestMob";
    protected readonly EntProtoId _wall = "KsClownCarDriveTestWall";

    [TestPrototypes]
    protected const string ClownCarDrivePrototypes = @"
- type: entity
  parent: MobHuman
  id: KsClownCarDriveTestMob

- type: entity
  parent: KsClownCar
  id: KsClownCarOldRunOverTestCar
  components:
  - type: KsClownCar
    requiredClownAttire: 0
    kidnapOnlyStanding: false

- type: entity
  id: KsClownCarDriveTestWall
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        mask:
        - FullTileMask
        layer:
        - WallLayer
";

    protected async Task<(EntityUid Car, KsClownCarComponent Comp, List<EntityUid> Occupants)> SpawnCarWithDriverAsync(
        EntProtoId? carPrototype = null)
    {
        EntityUid car = default;
        var occupants = new List<EntityUid>();
        KsClownCarComponent comp = default!;
        var started = false;
        await Server.WaitPost(() =>
        {
            car = SEntMan.SpawnEntity(carPrototype ?? _car, OriginCoordinates);
            comp = SEntMan.GetComponent<KsClownCarComponent>(car);
            KsClownCarTestAttire.Equip(SEntMan, SPlayer, comp.RequiredClownAttire);
            started = SEntMan.System<KsClownCarSystem>().TryStartEnter((car, comp), SPlayer, SPlayer);
            occupants.Add(SPlayer);
        });
        Assert.That(started, "precondition: the attired player starts self-entry");
        var entryTicks = (int)Math.Ceiling(comp.EntryDelay.TotalSeconds * TickRate) + 5;
        await RunTicks(entryTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(comp.Driver, Is.EqualTo(SPlayer), "precondition: the player self-entered as driver");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(car).Operator, Is.EqualTo(SPlayer),
                "precondition: the driver operates the car");
        });
        return (car, comp, occupants);
    }

    protected bool InCarContainer(EntityUid car, EntityUid mob, KsClownCarComponent? component = null)
    {
        component ??= SEntMan.GetComponent<KsClownCarComponent>(car);
        return SEntMan.System<SharedContainerSystem>().TryGetContainer(car, component.ContainerId, out var container) &&
               container.Contains(mob);
    }

    protected bool ClientContainerContains(EntityUid clientCar, EntityUid clientMob)
    {
        var comp = CEntMan.GetComponent<KsClownCarComponent>(clientCar);
        return CEntMan.System<SharedContainerSystem>().TryGetContainer(clientCar, comp.ContainerId, out var container) &&
               container.Contains(clientMob);
    }

    protected bool ClientInCarContainer(EntityUid serverCar, EntityUid serverMob)
    {
        return ClientContainerContains(ToClient(serverCar), ToClient(serverMob));
    }

    protected async Task<EntityUid> AddPassengerAsync(EntityUid car, KsClownCarComponent comp, Vector2 position)
    {
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnEntity(_mob, OriginCoordinates.Offset(position));
            RemoveBarotrauma(mob);
            SEntMan.System<KsClownCarSystem>().ForceInsert((car, comp), mob);
        });
        await RunTicks(5);
        return mob;
    }

    protected void RemoveBarotrauma(EntityUid mob)
    {
        if (SEntMan.HasComponent<Content.Server.Atmos.Components.BarotraumaComponent>(mob))
            SEntMan.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(mob);
    }

    protected static Vector2 MoveVector(DirectionFlag direction)
    {
        return direction.AsDir().ToVec();
    }

    protected float RunUpDistance(EntityUid car, float minSpeed)
    {
        var acceleration = SEntMan.GetComponent<MovementSpeedModifierComponent>(car).Acceleration;
        var timeToMinSpeed = minSpeed / MathF.Max(acceleration, 0.01f);
        var runUp = minSpeed * timeToMinSpeed + TopSpeed(car) * 2f;
        return MathF.Min(FloorRadius - 2f, MathF.Max(4f, runUp));
    }

    protected async Task<EntityUid> SpawnRunOverMobAsync(Vector2 facing, float distance, bool knockedDown)
    {
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnEntity(_mob, OriginCoordinates.Offset(facing * distance));
            RemoveBarotrauma(mob);
            if (knockedDown)
                SEntMan.System<SharedStunSystem>().TryKnockdown(mob, TimeSpan.FromSeconds(60), refresh: true, autoStand: false);
        });
        await RunTicks(5);
        return mob;
    }

    protected async Task<(bool Reached, float SpeedBeforeContact)> DriveUntilAsync(EntityUid car, Func<bool> reached)
    {
        var reachedFlag = false;
        var approachSpeed = 0f;
        var speedBeforeContact = 0f;
        await SetMovementKey(DirectionFlag.North, BoundKeyState.Down);
        try
        {
            for (var tick = 0; tick < TickRate * 4 && !reachedFlag; tick++)
            {
                await RunTicks(1);
                await Server.WaitPost(() =>
                {
                    if (reached())
                    {
                        reachedFlag = true;
                        speedBeforeContact = approachSpeed;
                        return;
                    }

                    var travel = MoveVector(DirectionFlag.North);
                    approachSpeed = MathF.Max(approachSpeed, Vector2.Dot(HullVelocity(car), travel));
                });
            }
        }
        finally
        {
            await SetMovementKey(DirectionFlag.North, BoundKeyState.Up);
        }

        return (reachedFlag, speedBeforeContact);
    }

    protected async Task AssertCrashPreconditionsAsync(EntityUid car, KsClownCarComponent comp, List<EntityUid> occupants)
    {
        await Server.WaitAssertion(() =>
        {
            var gridGravity = SEntMan.GetComponentOrNull<GravityComponent>(MapData.Grid.Owner);
            var mapGravity = SEntMan.GetComponentOrNull<GravityComponent>(MapData.MapUid);
            Assert.That((gridGravity?.Enabled ?? false) || (mapGravity?.Enabled ?? false), Is.True,
                "precondition: gravity is enabled so the default-vehicle car can drive");
            Assert.That(comp.Occupants, Is.EquivalentTo(occupants), "precondition: everyone is inside");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(car).Operator, Is.EqualTo(SPlayer),
                "precondition: driven by the player");
        });
    }

    protected async Task<(bool Crashed, float MaxSpeed)> DriveUntilCrashAsync(EntityUid car, KsClownCarComponent comp)
    {
        var crashed = false;
        var maxSpeed = 0f;
        await SetMovementKey(DirectionFlag.North, BoundKeyState.Down);
        try
        {
            for (var tick = 0; tick < TickRate * 6 && !crashed; tick++)
            {
                await RunTicks(1);
                await Server.WaitPost(() =>
                {
                    maxSpeed = MathF.Max(maxSpeed, HullVelocity(car).Length());
                    crashed = SEntMan.HasComponent<KsCrewVehicleCrashLockedComponent>(car) ||
                              comp.Occupants.Count == 0;
                });
            }
        }
        finally
        {
            await SetMovementKey(DirectionFlag.North, BoundKeyState.Up);
        }
        return (crashed, maxSpeed);
    }

    protected async Task AssertStoppedAfterCrashAsync(EntityUid car, KsClownCarComponent comp, bool crashed, float maxSpeed)
    {
        var afterCrash = Vector2.Zero;
        await Server.WaitPost(() => afterCrash = HullPosition(car));
        await SetMovementKey(DirectionFlag.North, BoundKeyState.Down);
        try
        {
            await RunTicks(Math.Min(TickRate, 15));
        }
        finally
        {
            await SetMovementKey(DirectionFlag.North, BoundKeyState.Up);
        }

        await Server.WaitAssertion(() =>
        {
            var lockout = SEntMan.GetComponent<KsCrewVehicleCrashLockoutComponent>(car);
            Assert.That(maxSpeed, Is.GreaterThanOrEqualTo(lockout.MinImpactSpeed),
                $"precondition: the car reaches the lockout impact speed (maxSpeed={maxSpeed}, lockMin={lockout.MinImpactSpeed}, topSpeed={TopSpeed(car)})");
            Assert.That(crashed, "the car crashed into the wall");
            Assert.That(comp.Occupants, Is.Empty, "everyone is ejected from the occupant list");
            Assert.That(comp.Driver, Is.Null, "driver cleared");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(car).Operator, Is.Null, "operator removed");
            Assert.That(HullVelocity(car).Length(), Is.LessThan(0.05f), "the crash stopped the car");
            Assert.That((HullPosition(car) - afterCrash).Length(), Is.LessThan(0.05f),
                "a crash lockout prevents driving on immediately");
            Assert.That(SEntMan.GetComponent<InputMoverComponent>(car).CanMove, Is.False,
                "the crash lockout blocks CanMove");
            Assert.That(SEntMan.HasComponent<KsCrewVehicleCrashLockedComponent>(car), "crash lockout is active");
        });
    }

    protected async Task AssertCrashEjectedAsync(EntityUid car, KsClownCarComponent comp, List<EntityUid> occupants)
    {
        await Server.WaitAssertion(() =>
        {
            var transform = SEntMan.System<SharedTransformSystem>();
            var origin = transform.GetWorldPosition(car);
            foreach (var occupant in occupants)
            {
                Assert.That(InCarContainer(car, occupant), Is.False, "everyone is out of the car's container");
                Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(occupant), Is.False);
                Assert.That(SEntMan.HasComponent<StunnedComponent>(occupant), "ejected occupants are stunned");
                Assert.That(SEntMan.HasComponent<KnockedDownComponent>(occupant),
                    "ejected occupants are knocked down even without gravity");
                Assert.That(SEntMan.GetComponent<PhysicsComponent>(occupant).CanCollide, Is.True, "ejected occupants collide again");
                var distance = (transform.GetWorldPosition(occupant) - origin).Length();
                // The wall the car crashed into can depenetrate an occupant ejected towards it, so allow that push on
                //      the ring; the exact radius is checked away from obstacles in the resist-eject test.
                Assert.That(distance, Is.EqualTo(comp.EjectRadius).Within(0.5f),
                    "everyone lands on the deterministic ejection ring around the car");
            }
        });
    }

}
