#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.Push;
using Content.Shared._KS14.CrewVehicle.Smash;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     Hitting chairs does something visible: an anchored steel chair is smashed or damaged, and a loose office chair
///         is shoved by the car's push component instead of silently stopping it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarChairImpactTest : KsClownCarDriveTestBase
{
    private static readonly EntProtoId SteelChair = "Chair";
    private static readonly EntProtoId OfficeChair = "ChairOfficeLight";

    private float Along(EntityUid uid, Vector2 facing)
    {
        return Vector2.Dot(Transform.GetWorldPosition(uid), facing);
    }

    [Test]
    public async Task AnchoredChairIsDamagedOrSmashedOnImpact()
    {
        var (car, _, _) = await SpawnCarWithDriverAsync();
        var smash = SEntMan.GetComponent<KsCrewVehicleSmashComponent>(car);
        var facing = MoveVector(DirectionFlag.North);
        EntityUid chair = default;
        await Server.WaitPost(() =>
        {
            chair = SEntMan.SpawnEntity(SteelChair, OriginCoordinates.Offset(facing * RunUpDistance(car, smash.MinSpeed)));
        });
        await RunTicks(2);

        var gone = false;
        var damaged = false;
        var speedAtContact = 0f;
        var lastSpeed = 0f;
        await HoldAsync(car, DirectionFlag.North, TickRate * 4, () =>
        {
            gone = SEntMan.Deleted(chair);
            damaged = !gone && SEntMan.System<DamageableSystem>().GetTotalDamage(chair) > FixedPoint2.Zero;
            if (gone || damaged)
            {
                speedAtContact = lastSpeed;
                return true;
            }

            lastSpeed = HullVelocity(car).Length();
            return false;
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(gone || damaged, "the anchored chair is smashed or damaged, not silently ignored");
            Assert.That(speedAtContact, Is.GreaterThanOrEqualTo(smash.MinSpeed),
                "precondition: the car hit it fast enough to smash or crash");
            if (gone)
                Assert.That(HullVelocity(car).Length(), Is.GreaterThan(0f), "a smashed chair lets the car drive on");
        });
    }

    [Test]
    public async Task LooseOfficeChairIsShovedInsteadOfSilentlyStoppingTheCar()
    {
        var (car, _, _) = await SpawnCarWithDriverAsync();
        var facing = MoveVector(DirectionFlag.North);
        EntityUid chair = default;
        float chairStart = 0f;
        await Server.WaitPost(() =>
        {
            Assert.That(SEntMan.HasComponent<KsCrewVehiclePushComponent>(car), Is.True,
                "precondition: the car has the crew-vehicle push component");
            chair = SEntMan.SpawnEntity(OfficeChair, OriginCoordinates.Offset(facing * 3f));
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(chair).BodyType, Is.EqualTo(BodyType.Dynamic),
                "precondition: the office chair is a loose body");
            chairStart = Along(chair, facing);
        });
        await RunTicks(2);

        var moved = 0f;
        await HoldAsync(car, DirectionFlag.North, TickRate * 3, () =>
        {
            if (SEntMan.Deleted(chair))
                return false;
            moved = Along(chair, facing) - chairStart;
            return moved > 0.5f;
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(chair), Is.False, "the loose chair is shoved, not destroyed");
            Assert.That(moved, Is.GreaterThan(0.5f), "the car visibly pushes the office chair instead of stopping silently on it");
        });
    }
}
