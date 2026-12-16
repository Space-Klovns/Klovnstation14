#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server.Atmos.Components;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Standing;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarScratch2Test : KsClownCarDriveTestBase
{
    [TestCase(0f, 0f)]
    [TestCase(0.25f, 0f)]
    [TestCase(0f, 0.25f)]
    public async Task SpawnOnMovingCar(float dx, float dy)
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync();
        var facing = MoveVector(DirectionFlag.North);
        await SetMovementKey(DirectionFlag.North, BoundKeyState.Down);
        try
        {
            await RunTicks(TickRate / 2);
            EntityUid mob = default;
            await Server.WaitPost(() =>
            {
                mob = SEntMan.SpawnEntity(_mob, OriginCoordinates);
                Transform.SetWorldPosition(mob, Transform.GetWorldPosition(car) + new Vector2(dx, dy));
                RemoveBarotrauma(mob);
                TestContext.Out.WriteLine($"spawn offset {dx},{dy}: car={Transform.GetWorldPosition(car)} mob={Transform.GetWorldPosition(mob)}");
            });
            var mobStart = Vector2.Zero;
            var carStart = Vector2.Zero;
            await Server.WaitPost(() =>
            {
                mobStart = Transform.GetWorldPosition(mob);
                carStart = Transform.GetWorldPosition(car);
            });
            for (var tick = 0; tick < TickRate * 2; tick++)
            {
                await RunTicks(1);
                if (tick % 20 == 0)
                {
                    await Server.WaitPost(() =>
                    {
                        var carPos = Transform.GetWorldPosition(car);
                        var mobPos = Transform.GetWorldPosition(mob);
                        var mobBody = SEntMan.GetComponent<PhysicsComponent>(mob);
                        TestContext.Out.WriteLine(
                            $"tick {tick}: carD={Vector2.Dot(carPos - carStart, facing):F2} mobD={Vector2.Dot(mobPos - mobStart, facing):F2} rel={(mobPos - carPos).Length():F2} mobVel={mobBody.LinearVelocity.Length():F2} under={SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(mob)} down={SEntMan.System<StandingStateSystem>().IsDown(mob)} inCar={InCarContainer(car, mob)}");
                    });
                }
            }
        }
        finally
        {
            await SetMovementKey(DirectionFlag.North, BoundKeyState.Up);
        }
    }

    [Test]
    public async Task CorpseRunOver()
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync();
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(car);
        var facing = MoveVector(DirectionFlag.North);
        EntityUid mob = default;
        var corpse = new EntProtoId("SalvageHumanCorpse");
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnEntity(corpse, OriginCoordinates.Offset(facing * RunUpDistance(car, runOver.MinSpeed)));
            RemoveBarotrauma(mob);
            var mobState = SEntMan.GetComponent<MobStateComponent>(mob);
            var standing = SEntMan.GetComponent<StandingStateComponent>(mob);
            var physics = SEntMan.GetComponent<PhysicsComponent>(mob);
            TestContext.Out.WriteLine(
                $"corpse: state={mobState.CurrentState} standing={standing.Standing} wake={SEntMan.HasComponent<CollisionWakeComponent>(mob)} canCollide={physics.CanCollide} body={physics.BodyType}");
        });
        await RunTicks(5);
        var (reached, speed) = await DriveUntilAsync(car, () => SEntMan.HasComponent<Content.Shared._KS14.Squish.KsSquishedComponent>(mob));
        await Server.WaitPost(() =>
        {
            var physics = SEntMan.GetComponent<PhysicsComponent>(mob);
            TestContext.Out.WriteLine(
                $"corpse result: squished={SEntMan.HasComponent<Content.Shared._KS14.Squish.KsSquishedComponent>(mob)} reached={reached} speed={speed:F2} under={SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(mob)} inCar={InCarContainer(car, mob)} carPos={Transform.GetWorldPosition(car)} mobPos={Transform.GetWorldPosition(mob)} wake={SEntMan.HasComponent<CollisionWakeComponent>(mob)} canCollide={physics.CanCollide} standing={SEntMan.GetComponent<StandingStateComponent>(mob).Standing}");
        });
    }
}
