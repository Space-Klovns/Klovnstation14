#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Fluids.EntitySystems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Content.Shared.Fluids.EntitySystems;
using Content.Shared.Gravity;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluids;

/// <summary>
///     The vapors one spray makes: how many, which way each goes and from where, what each takes out of the sprayer, and
///         which way the sprayer, or the grid it stands on, is pushed.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedSpraySystem))]
public sealed class KsSprayFanTest : GameTest
{
    private readonly EntProtoId _floatingSprayer = "KsSprayFanTestFloatingSprayer";
    private readonly EntProtoId _groundedSprayer = "KsSprayFanTestSprayer";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsSprayFanTestVapor
  components:
  - type: Vapor
  - type: Solution
    id: vapor
    solution:
      maxVol: 50
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.1
        hard: false

- type: entity
  id: KsSprayFanTestSprayer
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.2
        density: 50
  - type: Solution
    id: spray
    solution:
      maxVol: 100
      reagents:
      - ReagentId: Water
        Quantity: 100
  - type: Spray
    sprayedPrototype: KsSprayFanTestVapor
    transferAmount: 10
    sprayDistance: 3
    vaporAmount: 3
    vaporSpread: 90
    pushbackAmount: 20
    spraySound:
      path: /Audio/Effects/spray2.ogg

- type: entity
  parent: KsSprayFanTestSprayer
  id: KsSprayFanTestFloatingSprayer
  components:
  - type: GravityAffected
";

    /// <summary>
    ///     A fan is spread evenly about the aim, one vapor to every full transfer left, up to the most it makes; the vapors
    ///         start short of a near target and a way out towards a far one.
    /// </summary>
    [TestCase(2f, 100, new[] { -30f, 0f, 30f }, 0.75f)]
    [TestCase(9f, 100, new[] { -30f, 0f, 30f }, 0.75f)] // out of reach: as far as it goes
    [TestCase(0.5f, 100, new[] { -30f, 0f, 30f }, 0.25f)]
    [TestCase(2f, 25, new[] { -22.5f, 22.5f }, 0.75f)]
    [TestCase(2f, 5, new[] { 0f }, 0.75f)]
    public async Task VaporsFanOutAboutTheAim(float aimDistance, int volume, float[] expectedDegrees, float expectedStart)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var sprayerUid = SpawnSprayer(_groundedSprayer, map, volume, out var solution);
            var vapors = Spray(sprayerUid, new Vector2(0f, aimDistance));
            var sprayerPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(sprayerUid);

            // Aimed along +Y, so that a mix-up of the aim's angle with a zero one shows.
            var aim = new Vector2(0f, 1f);
            var degrees = vapors.Select(vapor => Angle.ShortestDistance(aim.ToAngle(), vapor.Direction).Degrees).ToArray();
            Assert.That(degrees, Is.EqualTo(expectedDegrees.Select(expected => (double)expected)).Within(0.01), "the fan's directions");
            Assert.Multiple(() =>
            {
                var sprayComponent = SEntMan.GetComponent<SprayComponent>(sprayerUid);
                foreach (var vapor in vapors)
                {
                    Assert.That(vapor.Lifetime, Is.LessThan((sprayComponent.SprayDistance - expectedStart) / sprayComponent.SprayVelocity + 0.01f), "a vapor flies past the spray's reach");
                    Assert.That((vapor.Position - sprayerPosition - aim * expectedStart).Length(), Is.LessThan(0.01f), "where a vapor starts");
                    Assert.That(vapor.Speed, Is.EqualTo(sprayComponent.SprayVelocity).Within(0.01f), "how fast a vapor flies");
                }

                var transferred = SEntMan.GetComponent<SprayComponent>(sprayerUid).TransferAmount / 3 * vapors.Count;
                Assert.That(solution.Comp.Solution.Volume, Is.EqualTo(FixedPoint2.Max(FixedPoint2.Zero, volume - transferred)), "what the spray took");
            });
        });
    }

    /// <summary>
    ///     Every vapor pushes against its own way out: a sprayer that floats, or else the grid under it.
    /// </summary>
    [Test]
    public async Task SprayPushesTheFloatingSprayerOrElseItsGrid([Values] bool floats)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var sprayerUid = SpawnSprayer(floats ? _floatingSprayer : _groundedSprayer, map, volume: 100, out _);
            Assert.That(SEntMan.System<SharedGravitySystem>().IsWeightless(sprayerUid), Is.EqualTo(floats), "precondition: whether it floats");

            var vapors = Spray(sprayerUid, new Vector2(0f, 2f));
            var pushback = SEntMan.GetComponent<SprayComponent>(sprayerUid).PushbackAmount;
            var expected = -vapors.Aggregate(Vector2.Zero, (sum, vapor) => sum + vapor.Direction.ToVec()) * pushback;

            var sprayerPhysics = SEntMan.GetComponent<PhysicsComponent>(sprayerUid);
            var sprayerMomentum = sprayerPhysics.LinearVelocity * sprayerPhysics.Mass;
            var gridVelocity = SEntMan.GetComponent<PhysicsComponent>(map.Grid.Owner).LinearVelocity;
            Assert.Multiple(() =>
            {
                if (floats)
                {
                    Assert.That((sprayerMomentum - expected).Length(), Is.LessThan(0.01f), $"the sprayer's momentum {sprayerMomentum}, not {expected}");
                    Assert.That(gridVelocity, Is.EqualTo(Vector2.Zero), "a floating sprayer pushed the grid");
                }
                else
                {
                    Assert.That(sprayerMomentum, Is.EqualTo(Vector2.Zero), "a standing sprayer pushed itself");
                    Assert.That(Vector2.Dot(gridVelocity.Normalized(), expected.Normalized()), Is.GreaterThan(0.999f), $"the grid went {gridVelocity}");
                }
            });
        });
    }

    private EntityUid SpawnSprayer(EntProtoId prototype, TestMapData map, int volume, out Entity<SolutionComponent> solution)
    {
        var sprayerUid = SEntMan.SpawnEntity(prototype, map.GridCoords);
        var solutionSystem = SEntMan.System<SharedSolutionContainerSystem>();
        Assert.That(solutionSystem.TryGetSolution(sprayerUid, "spray", out var found, out _), Is.True, "precondition: it holds a solution");
        solution = found!.Value;
        solutionSystem.SplitSolution(solution, solution.Comp.Solution.Volume - volume);
        return sprayerUid;
    }

    /// <summary>
    ///     Sprays at <paramref name="offset"/> from the sprayer.
    /// </summary>
    private List<(Vector2 Position, Angle Direction, float Speed, float Lifetime)> Spray(EntityUid sprayerUid, Vector2 offset)
    {
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        SEntMan.System<SpraySystem>().Spray((sprayerUid, SEntMan.GetComponent<SprayComponent>(sprayerUid)),
            transformSystem.GetMapCoordinates(sprayerUid).Offset(offset));

        var vapors = new List<(EntityUid Uid, Vector2 Position, Angle Direction, float Speed, float Lifetime)>();
        var query = SEntMan.EntityQueryEnumerator<VaporComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out _, out var physicsComponent))
        {
            var velocity = physicsComponent.LinearVelocity;
            vapors.Add((uid, transformSystem.GetWorldPosition(uid), velocity.ToAngle(), velocity.Length(), SEntMan.GetComponent<TimedDespawnComponent>(uid).Lifetime));
        }

        return vapors.OrderBy(vapor => vapor.Uid).Select(vapor => (vapor.Position, vapor.Direction, vapor.Speed, vapor.Lifetime)).ToList();
    }
}
