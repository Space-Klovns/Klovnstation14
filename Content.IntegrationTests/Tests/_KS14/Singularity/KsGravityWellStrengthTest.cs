#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Singularity.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Singularity;

/// <summary>
///     Gravity wells pulse more often than the 0.5 s they used to, and pull as hard per second as they did then. A pulse
///         then was worth the time since the last one, which was the period and the tick it was late by: 16 ticks of
///         force every 0.5 s of game time at 30 ticks per second, not 15.
/// </summary>
public sealed class KsGravityWellStrengthTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const float Acceleration = 10f;
    private const float Distance = 4f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGravityStrengthTestWell
  components:
  - type: GravityWell
    maxRange: 10
    baseRadialAcceleration: 10

- type: entity
  id: KsGravityStrengthTestProbe
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.2
        density: 100
";

    [Test]
    public async Task TestPullPerSecondIsWhatItWasAtHalfSecondPulses()
    {
        var map = await Pair.CreateTestMap();
        var timing = Server.ResolveDependency<IGameTiming>();
        var physicsSystem = Server.EntMan.System<SharedPhysicsSystem>();
        var transformSystem = Server.EntMan.System<SharedTransformSystem>();

        EntityUid probeUid = default;
        var origin = map.MapCoords.Position + new Vector2(20f, 20f);
        var probePosition = origin + new Vector2(Distance, 0f);
        await Server.WaitPost(() =>
            probeUid = Server.EntMan.SpawnEntity("KsGravityStrengthTestProbe", new MapCoordinates(probePosition, map.MapId)));
        await Pair.RunTicksSync(5);

        // Speed gained since the last look, with the probe put back where it was.
        float Take()
        {
            var gained = -Server.EntMan.GetComponent<PhysicsComponent>(probeUid).LinearVelocity.X;
            physicsSystem.SetLinearVelocity(probeUid, Vector2.Zero);
            transformSystem.SetWorldPosition(probeUid, probePosition);
            return gained;
        }

        // What one second of pull gives, through the same physics.
        await Server.WaitPost(() =>
        {
            Take();
            Server.EntMan.System<GravityWellSystem>().GravPulse(new MapCoordinates(origin, map.MapId), 10f, 0f, Acceleration);
        });
        await Pair.RunTicksSync(1);

        var perSecond = 0f;
        await Server.WaitPost(() => perSecond = Take());
        Assert.That(perSecond, Is.GreaterThan(0f), "the probe was not pulled at all");

        await Server.WaitPost(() => Server.EntMan.SpawnEntity("KsGravityStrengthTestWell", new MapCoordinates(origin, map.MapId)));

        var ticks = (int) timing.TickRate * 10;
        var total = 0f;

        // From one pulse to another, so that the wait for the first is not counted as part of the time pulled for.
        var firstPulse = 0f;
        for (var i = 0; i < ticks && firstPulse <= 0f; i++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => firstPulse = Take());
        }

        Assert.That(firstPulse, Is.GreaterThan(0f), "the well never pulsed");

        for (var i = 0; i < ticks; i++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => total += Take());
        }

        var halfSecond = TimeSpan.FromSeconds(0.5);
        var ticksPerOldPulse = (halfSecond.Ticks + timing.TickPeriod.Ticks - 1) / timing.TickPeriod.Ticks;
        var oldStrength = (double) (ticksPerOldPulse * timing.TickPeriod.Ticks) / halfSecond.Ticks;
        var seconds = ticks * timing.TickPeriod.TotalSeconds;

        TestContext.Out.WriteLine($"seconds of pull per second: {total / perSecond / seconds}, expected {oldStrength}");
        Assert.That(total / perSecond / seconds, Is.EqualTo(oldStrength).Within(oldStrength * 0.015),
            "seconds' worth of pull given per second of game time");
    }
}
