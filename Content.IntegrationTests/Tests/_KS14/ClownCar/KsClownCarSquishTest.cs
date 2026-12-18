#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.Squish;
using Content.Shared.Sprite;
using Content.Shared.Stunnable;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The clown car stacks horizontal squishes on a downed mob it keeps running over, up to its configured maximum,
///         and restores the mob's scale when the squish ends.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarSquishTest : KsClownCarDriveTestBase
{
    [Test]
    public async Task RepeatedRunOversIncreaseHorizontalSquishToMaximumThenRestore()
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync();
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(car);
        var facing = MoveVector(DirectionFlag.North);
        var visuals = SEntMan.System<SharedScaleVisualsSystem>();
        var physics = SEntMan.System<SharedPhysicsSystem>();
        var mob = await SpawnRunOverMobAsync(facing, RunUpDistance(car, runOver.MinSpeed), knockedDown: true);
        var maxLevel = comp.SmushMaxLevel;
        Vector2 originalScale = default;

        await Server.WaitAssertion(() =>
        {
            Assert.That(maxLevel, Is.GreaterThan(1), "precondition: the live car can stack squishes");
            originalScale = visuals.GetSpriteScale(mob);
        });

        for (var hit = 1; hit <= maxLevel + 1; hit++)
        {
            var expectedLevel = Math.Min(hit, maxLevel);
            if (hit > 1)
            {
                await Server.WaitPost(() =>
                {
                    physics.SetLinearVelocity(car, Vector2.Zero);
                    physics.SetLinearVelocity(mob, Vector2.Zero);
                    SEntMan.System<SharedStunSystem>().TryKnockdown(mob, TimeSpan.FromSeconds(60),
                        refresh: true, autoStand: false);
                });
                await RunTicks(2);
                await Server.WaitPost(() =>
                {
                    Assert.That(SEntMan.System<KsCrewVehicleRunOverSystem>().IsUnder(mob, car), Is.False,
                        $"hit {hit}: the stopped car released the mob from under the hull");
                    var transformSystem = SEntMan.System<SharedTransformSystem>();
                    var carPosition = transformSystem.GetWorldPosition(car);
                    transformSystem.SetWorldPosition(mob, carPosition + facing * 1.5f);
                    physics.WakeBody(mob);
                    physics.SetLinearVelocity(car, facing * 5f);
                });
            }

            var levelReached = false;
            await SetMovementKey(DirectionFlag.North, BoundKeyState.Down);
            try
            {
                for (var tick = 0; tick < TickRate * 3 && !levelReached; tick++)
                {
                    await RunTicks(1);
                    await Server.WaitPost(() =>
                    {
                        if (!SEntMan.TryGetComponent<KsSquishedComponent>(mob, out var squished))
                            return;
                        if (squished.Level == expectedLevel)
                            levelReached = true;
                    });
                }
            }
            finally
            {
                await SetMovementKey(DirectionFlag.North, BoundKeyState.Up);
            }

            await Server.WaitAssertion(() =>
            {
                Assert.That(levelReached, $"hit {hit}: the car squished the mob to level {expectedLevel}");
                var squished = SEntMan.GetComponent<KsSquishedComponent>(mob);
                Assert.That(squished.Horizontal, Is.True, $"hit {hit}: squish is horizontal");
                Assert.That(squished.Level, Is.EqualTo(expectedLevel), $"hit {hit}: squish level");
                var widthFactor = MathF.Pow(5f / 7f, expectedLevel);
                var heightFactor = MathF.Pow(7f / 5f, expectedLevel);
                var scale = visuals.GetSpriteScale(mob);
                Assert.That(scale.X, Is.EqualTo(originalScale.X * widthFactor).Within(0.001f),
                    $"hit {hit}: width is squished more with each level");
                Assert.That(scale.Y, Is.EqualTo(originalScale.Y * heightFactor).Within(0.001f),
                    $"hit {hit}: height stretches more with each level");
                physics.SetLinearVelocity(car, Vector2.Zero);
                physics.SetLinearVelocity(mob, Vector2.Zero);
            });
        }

        var maxTicks = (int)Math.Ceiling(comp.SmushDuration.TotalSeconds * TickRate) + TickRate * 2;
        var restored = false;
        for (var tick = 0; tick < maxTicks && !restored; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => restored = !SEntMan.HasComponent<KsSquishedComponent>(mob));
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(restored, "the squish ends after SmushDuration");
            var scale = visuals.GetSpriteScale(mob);
            Assert.That(scale.X, Is.EqualTo(originalScale.X).Within(0.001f), "original width is restored");
            Assert.That(scale.Y, Is.EqualTo(originalScale.Y).Within(0.001f), "original height is restored");
        });
    }
}
