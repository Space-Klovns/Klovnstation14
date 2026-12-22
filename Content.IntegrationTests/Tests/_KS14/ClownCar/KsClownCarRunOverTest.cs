#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.Squish;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Sprite;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     Run-over regressions: a mob spawned on a moving car isn't glued to it, and a sleeping corpse run over is smushed
///         like any downed mob.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarRunOverTest : KsClownCarDriveTestBase
{
    private static readonly EntProtoId CorpseProto = "SalvageHumanCorpse";

    [TestCase(0f, 0f)]
    [TestCase(0.25f, 0f)]
    public async Task MobSpawnedOnDrivenCarIsNotCarriedAlong(float offsetX, float offsetY)
    {
        var (car, _, _) = await SpawnCarWithDriverAsync();
        var facing = MoveVector(DirectionFlag.North);
        await SetMovementKey(DirectionFlag.North, BoundKeyState.Down);
        try
        {
            await RunTicks(TickRate / 2);
            EntityUid mob = default;
            await Server.WaitPost(() =>
            {
                mob = SEntMan.SpawnEntity(_mob, OriginCoordinates);
                RemoveBarotrauma(mob);
                Transform.SetWorldPosition(mob, Transform.GetWorldPosition(car) + new Vector2(offsetX, offsetY));
            });
            await RunTicks(1);

            Vector2 carStart = default;
            Vector2 mobStart = default;
            await Server.WaitPost(() =>
            {
                carStart = Transform.GetWorldPosition(car);
                mobStart = Transform.GetWorldPosition(mob);
            });
            await RunTicks(TickRate * 2);
            await Server.WaitAssertion(() =>
            {
                var carMoved = Vector2.Dot(Transform.GetWorldPosition(car) - carStart, facing);
                var mobMoved = Vector2.Dot(Transform.GetWorldPosition(mob) - mobStart, facing);
                Assert.That(carMoved, Is.GreaterThan(1f), "the car keeps moving");
                Assert.That(mobMoved, Is.LessThan(0.5f),
                    $"a mob spawned on the moving car is not carried along (moved {mobMoved:F2})");
                Assert.That(InCarContainer(car, mob), Is.False, "and is not inserted into the car");
                Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(mob), Is.False, "nor an occupant");
                Assert.That(SEntMan.System<KsCrewVehicleRunOverSystem>().IsUnder(mob, car), Is.False, "nor under the hull");
                Assert.That(Transform.GetParentUid(mob), Is.Not.EqualTo(car), "nor attached to the car");
            });
        }
        finally
        {
            await SetMovementKey(DirectionFlag.North, BoundKeyState.Up);
        }
    }

    [Test]
    public async Task CorpseRunOverIsSmushedNotInsertedAndReleasedWhenCarStops()
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync();
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(car);
        var facing = MoveVector(DirectionFlag.North);
        var visuals = SEntMan.System<SharedScaleVisualsSystem>();
        var damageable = SEntMan.System<DamageableSystem>();
        var (corpse, asleep) = await SpawnSleepingCorpseAsync(car, facing);

        Vector2 originalScale = default;
        FixedPoint2 baselineDamage = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<MobStateComponent>(corpse).CurrentState, Is.EqualTo(MobState.Dead),
                "precondition: spawned corpse is dead");
            Assert.That(asleep, "precondition: the sleeping corpse has its collision taken away");
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(corpse), Is.True, "precondition: corpse is down");
            originalScale = visuals.GetSpriteScale(corpse);
            baselineDamage = damageable.GetTotalDamage(corpse);
        });

        var underHull = false;
        var (reached, speed) = await DriveUntilAsync(car, () =>
        {
            underHull |= SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(corpse);
            return SEntMan.HasComponent<KsSquishedComponent>(corpse);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(reached, $"driving over a sleeping corpse smushes it (speed={speed:F2})");
            Assert.That(speed, Is.GreaterThanOrEqualTo(runOver.MinSpeed), "precondition: the car was at run-over speed");
            Assert.That(underHull, "precondition: the corpse is marked under the hull while passed over");
            AssertSquished(visuals, corpse, originalScale, 1);
            Assert.That(SEntMan.HasComponent<StunnedComponent>(corpse), Is.True, "the corpse is stunned");
            Assert.That(InCarContainer(car, corpse), Is.False, "the corpse is not inserted into the car");
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(corpse), Is.False, "nor an occupant");
            Assert.That(comp.Occupants, Does.Not.Contain(corpse));
            Assert.That(damageable.GetTotalDamage(corpse), Is.EqualTo(baselineDamage), "smushing deals no damage");
            SEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(car, Vector2.Zero);
        });
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(corpse), Is.False,
                "a stopped car releases the corpse from under the hull");
        });

        var restored = await WaitUntilUnsquishedAsync(corpse, comp.SmushDuration);
        await Server.WaitAssertion(() =>
        {
            Assert.That(restored, "the corpse's squish ends after SmushDuration");
            var scale = visuals.GetSpriteScale(corpse);
            Assert.That(scale.X, Is.EqualTo(originalScale.X).Within(0.001f), "original width is restored");
            Assert.That(scale.Y, Is.EqualTo(originalScale.Y).Within(0.001f), "original height is restored");
        });
    }

    private async Task<(EntityUid Corpse, bool Asleep)> SpawnSleepingCorpseAsync(EntityUid car, Vector2 facing)
    {
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(car);
        EntityUid corpse = default;
        await Server.WaitPost(() =>
        {
            corpse = SEntMan.SpawnEntity(CorpseProto,
                OriginCoordinates.Offset(facing * RunUpDistance(car, runOver.MinSpeed)));
            RemoveBarotrauma(corpse);
        });

        var asleep = false;
        for (var tick = 0; tick < TickRate && !asleep; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => asleep = !SEntMan.GetComponent<PhysicsComponent>(corpse).CanCollide);
        }
        return (corpse, asleep);
    }

    private void AssertSquished(SharedScaleVisualsSystem visuals, EntityUid mob, Vector2 originalScale, int level)
    {
        var squished = SEntMan.GetComponent<KsSquishedComponent>(mob);
        Assert.That(squished.Horizontal, Is.True, "the squish is horizontal");
        Assert.That(squished.Level, Is.EqualTo(level), "squish level");
        var widthFactor = MathF.Pow(5f / 7f, level);
        var heightFactor = MathF.Pow(7f / 5f, level);
        var scale = visuals.GetSpriteScale(mob);
        Assert.That(scale.X, Is.EqualTo(originalScale.X * widthFactor).Within(0.001f), "squished width");
        Assert.That(scale.Y, Is.EqualTo(originalScale.Y * heightFactor).Within(0.001f), "stretched height");
    }

    private async Task<bool> WaitUntilUnsquishedAsync(EntityUid mob, TimeSpan duration)
    {
        var maxTicks = (int)Math.Ceiling(duration.TotalSeconds * TickRate) + TickRate * 2;
        var restored = false;
        for (var tick = 0; tick < maxTicks && !restored; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => restored = !SEntMan.HasComponent<KsSquishedComponent>(mob));
        }
        return restored;
    }
}
