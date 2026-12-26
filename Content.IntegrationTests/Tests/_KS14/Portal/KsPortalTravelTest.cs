#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Portal;
using Content.Shared._KS14.Portal;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Teleportation.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._KS14.Portal;

/// <summary>
///     Seamless crossing of view portals: an entity whose centre crosses a doorway ends up the same distance
///         past the linked doorway, with its velocity turned by the doorways' relative rotation, and is not
///         sent back by the doorway it arrives at.
/// </summary>
[TestFixture]
public sealed class KsPortalTravelTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestTravelMob
  components:
  - type: Physics
    bodyType: Dynamic
    fixedRotation: true
    bodyStatus: InAir
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.25
        density: 10
        hard: true
        layer:
        - MidImpassable
        mask:
        - Impassable
# The stock portal (BasePortal) as the hand teleporter makes it, minus the anchoring, which needs a floor.
- type: entity
  id: KsTestPlayerPortal
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      portalFixture:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.25,-0.48,0.25,0.48""
        mask:
        - FullTileMask
        layer:
        - WallLayer
        hard: false
  - type: Portal
- type: entity
  id: KsTestTravelMover
  components:
  - type: Physics
    bodyType: KinematicController
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.25
        density: 10
        hard: true
        layer:
        - MidImpassable
        mask:
        - Impassable
";

    private const string PortalProto = "KsViewDoorway";
    private const string AdminPortalProto = "KsViewPortal";
    private const float Speed = 4f;

    private static readonly Vector2 FirstPosition = Vector2.Zero;
    private static readonly Vector2 SecondPosition = new(30f, 5f);

    private Task<(EntityUid First, EntityUid Second, MapId MapId)> SpawnLinkedPortalsAsync(Angle secondRotation)
        => SpawnLinkedPortalsAsync(FirstPosition, SecondPosition, secondRotation);

    private async Task<(EntityUid First, EntityUid Second, MapId MapId)> SpawnLinkedPortalsAsync(
        Vector2 firstPosition,
        Vector2 secondPosition,
        Angle secondRotation)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        EntityUid first = default, second = default;
        await server.WaitPost(() =>
        {
            var transformSystem = server.EntMan.System<TransformSystem>();
            first = server.EntMan.SpawnEntity(PortalProto, new MapCoordinates(firstPosition, testMap.MapId));
            second = server.EntMan.SpawnEntity(PortalProto, new MapCoordinates(secondPosition, testMap.MapId));
            transformSystem.SetWorldRotation(second, secondRotation);

            Assert.That(server.EntMan.System<LinkedEntitySystem>().TryLink(first, second), Is.True);
        });

        return (first, second, testMap.MapId);
    }

    private async Task<EntityUid> SpawnMobAsync(Vector2 position, Vector2 velocity, MapId mapId)
    {
        var server = Pair.Server;
        EntityUid mob = default;
        await server.WaitPost(() =>
        {
            mob = server.EntMan.SpawnEntity("KsTestTravelMob", new MapCoordinates(position, mapId));
            server.EntMan.System<SharedPhysicsSystem>().SetLinearVelocity(mob, velocity);
        });

        return mob;
    }

    private async Task SetVelocityAsync(EntityUid mob, Vector2 velocity)
    {
        var server = Pair.Server;
        await server.WaitPost(() => server.EntMan.System<SharedPhysicsSystem>().SetLinearVelocity(mob, velocity));
    }

    private (Vector2 Position, Vector2 Velocity) Sample(EntityUid mob)
    {
        var entityManager = Pair.Server.EntMan;
        return (
            entityManager.System<TransformSystem>().GetWorldPosition(mob),
            entityManager.GetComponent<PhysicsComponent>(mob).LinearVelocity);
    }

    private Vector2 InFrameOf(EntityUid portal, Vector2 worldPoint)
    {
        var (position, rotation) = Pair.Server.EntMan.System<TransformSystem>().GetWorldPositionRotation(portal);
        return KsPortalTransform.ToPortalFrame(worldPoint, position, rotation);
    }

    [Test]
    public async Task TestCrossingLandsPastLinkedPortalWithSameOffsetAndDoesNotReturn()
    {
        var (first, second, mapId) = await SpawnLinkedPortalsAsync(Angle.Zero);

        // 0.4 to the side of centre, one unit before the doorway, walking straight at it.
        var mob = await SpawnMobAsync(new Vector2(0.4f, -1f), new Vector2(0f, Speed), mapId);

        await Pair.RunTicksSync(30);

        await Pair.Server.WaitAssertion(() =>
        {
            var (position, velocity) = Sample(mob);
            var local = InFrameOf(second, position);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(local.X, Is.EqualTo(0.4f).Within(0.05f), $"Lateral offset not kept; the mob is at {position}.");
                Assert.That(local.Y, Is.GreaterThan(0.5f).And.LessThan(6f), $"The mob is not beyond the linked doorway; it is at {position}.");
                Assert.That(velocity.Y, Is.EqualTo(Speed).Within(0.4f));
            }
        });

        // Turn it round: it has to come back through the doorway it arrived at, to the first one.
        await SetVelocityAsync(mob, new Vector2(0f, -Speed));
        await Pair.RunTicksSync(30);

        await Pair.Server.WaitAssertion(() =>
        {
            var (position, _) = Sample(mob);
            var local = InFrameOf(first, position);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(local.X, Is.EqualTo(0.4f).Within(0.05f), $"The way back lost the offset; the mob is at {position}.");
                Assert.That(local.Y, Is.LessThan(-0.5f).And.GreaterThan(-6f), $"The mob did not come back through the first doorway; it is at {position}.");
            }
        });
    }

    [Test]
    public async Task TestWideDoorwayNominatesTravellersAlongItsWholeWidth()
    {
        var (first, second, mapId) = await SpawnLinkedPortalsAsync(Angle.Zero);
        var server = Pair.Server;

        await server.WaitPost(() =>
        {
            var travelSystem = server.EntMan.System<KsPortalTravelSystem>();
            foreach (var portal in new[] { first, second })
            {
                var view = server.EntMan.GetComponent<KsPortalViewComponent>(portal);
                travelSystem.SetWidth((portal, view), 20f);
            }
        });

        await server.WaitAssertion(() =>
        {
            // The sensor follows the width: the doorway plus the margin to either end.
            var fixture = server.EntMan.System<FixtureSystem>().GetFixtureOrNull(first, KsPortalTravelSystem.SensorFixtureId);
            Assert.That(fixture, Is.Not.Null);
            var extent = fixture!.Shape.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0);
            Assert.That(extent.Right, Is.EqualTo(11.5f).Within(0.05f), "sensor not resized to the width");
        });

        // 8.6 to the side: far outside the prototype's default sensor, near the end of the 20 wide doorway.
        var mob = await SpawnMobAsync(new Vector2(8.6f, -1f), new Vector2(0f, Speed), mapId);

        await Pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            var (position, _) = Sample(mob);
            var local = InFrameOf(second, position);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(local.X, Is.EqualTo(8.6f).Within(0.05f), $"Lateral offset not kept; the mob is at {position}.");
                Assert.That(local.Y, Is.GreaterThan(0.5f).And.LessThan(6f), $"The mob did not cross the wide doorway; it is at {position}.");
            }
        });
    }

    [Test]
    public async Task TestShortHallwayBetweenLinkedPortalsLoops()
    {
        // An "infinite hallway": the north portal leads to the south one, both facing the same way. Short enough
        //      that walking from one to the other, the traveller is still near the one it just came out of.
        const float hallwayLength = 2.5f;
        var (_, _, mapId) = await SpawnLinkedPortalsAsync(Vector2.Zero, new Vector2(0f, -hallwayLength), Angle.Zero);

        var mob = await SpawnMobAsync(new Vector2(0f, -1.5f), new Vector2(0f, Speed), mapId);

        // Long enough to walk the hallway several times over.
        for (var step = 0; step < 6; step++)
        {
            await Pair.RunTicksSync(10);

            await Pair.Server.WaitAssertion(() =>
            {
                var (position, velocity) = Sample(mob);

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(position.Y, Is.InRange(-hallwayLength - 0.1f, 0.1f),
                        $"The traveller walked out of the hallway; it is at {position}.");
                    Assert.That(velocity.Y, Is.GreaterThan(Speed * 0.5f), "The traveller was turned around.");
                }
            });
        }
    }

    [TestCase(2.5f)]
    [TestCase(6f)]
    public async Task TestWalkingMoverLoopsAHallway(float hallwayLength)
    {
        // The same hallway, walked by an input mover holding north, the way a player walks it.
        var (_, _, mapId) = await SpawnLinkedPortalsAsync(Vector2.Zero, new Vector2(0f, -hallwayLength), Angle.Zero);
        var server = Pair.Server;

        EntityUid mob = default;
        await server.WaitPost(() =>
        {
            mob = server.EntMan.SpawnEntity("KsTestTravelMover", new MapCoordinates(new Vector2(0f, -hallwayLength + 0.5f), mapId));
            var mover = new Entity<InputMoverComponent>(mob, server.EntMan.GetComponent<InputMoverComponent>(mob));
            server.EntMan.System<SharedMoverController>().SetVelocityDirection(mover, Direction.North, subTick: 0, enabled: true);
        });

        var crossings = 0;
        var lastY = float.NaN;

        for (var step = 0; step < 40; step++)
        {
            await Pair.RunTicksSync(5);

            await server.WaitAssertion(() =>
            {
                var (position, _) = Sample(mob);
                Assert.That(position.Y, Is.InRange(-hallwayLength - 0.1f, 0.1f),
                    $"The mover walked out of the hallway; it is at {position}.");

                // Coming out of the south portal shows as a jump backwards.
                if (!float.IsNaN(lastY) && position.Y < lastY - 1f)
                    crossings++;

                lastY = position.Y;
            });
        }

        Assert.That(crossings, Is.GreaterThanOrEqualTo(2), "The mover did not loop the hallway more than once.");
    }

    [Test]
    public async Task TestVvWriteOfWidthResizesTheSensor()
    {
        var (first, _, _) = await SpawnLinkedPortalsAsync(Angle.Zero);
        var server = Pair.Server;

        // The command an admin would type. Width itself is read-only to VV, so this only lands at all if the
        //      registered path takes it, and only resizes the sensor if that path goes through SetWidth.
        var consoleHost = server.ResolveDependency<Robust.Shared.Console.IConsoleHost>();
        await server.WaitPost(() => consoleHost.ExecuteCommand($"vvwrite /entity/{first.Id}/KsPortalView/Width 20"));

        await server.WaitAssertion(() =>
        {
            var view = server.EntMan.GetComponent<KsPortalViewComponent>(first);
            var fixture = server.EntMan.System<FixtureSystem>().GetFixtureOrNull(first, KsPortalTravelSystem.SensorFixtureId);
            Assert.That(fixture, Is.Not.Null);
            var extent = fixture!.Shape.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(view.Width, Is.EqualTo(20f), "vvwrite did not change the width");
                Assert.That(extent.Right, Is.EqualTo(11.5f).Within(0.05f), "vvwrite changed the width but not the sensor");
            }
        });
    }

    [Test]
    public async Task TestRotatedDestinationTurnsPositionVelocityAndFacing()
    {
        var (_, second, mapId) = await SpawnLinkedPortalsAsync(new Angle(MathF.PI / 2f));

        var mob = await SpawnMobAsync(new Vector2(0.4f, -1f), new Vector2(0f, Speed), mapId);

        await Pair.RunTicksSync(30);

        await Pair.Server.WaitAssertion(() =>
        {
            var (position, velocity) = Sample(mob);
            var local = InFrameOf(second, position);
            var rotation = Pair.Server.EntMan.System<TransformSystem>().GetWorldRotation(mob);

            using (Assert.EnterMultipleScope())
            {
                // In the destination's own frame everything looks exactly as it did in the source's.
                Assert.That(local.X, Is.EqualTo(0.4f).Within(0.05f), $"Lateral offset not kept; the mob is at {position}.");
                Assert.That(local.Y, Is.GreaterThan(0.5f).And.LessThan(6f), $"The mob is not beyond the linked doorway; it is at {position}.");

                // The destination is turned a quarter turn, so the world velocity is too.
                Assert.That(velocity.X, Is.EqualTo(-Speed).Within(0.4f));
                Assert.That(velocity.Y, Is.EqualTo(0f).Within(0.05f));

                Assert.That(Angle.ShortestDistance(rotation, new Angle(MathF.PI / 2f)).Theta, Is.EqualTo(0f).Within(0.01f));
            }
        });
    }

    [Test]
    public async Task TestCrossingToAnotherMap()
    {
        var server = Pair.Server;
        var firstMap = await Pair.CreateTestMap();
        var secondMap = await Pair.CreateTestMap();

        EntityUid first = default, second = default;
        await server.WaitPost(() =>
        {
            first = server.EntMan.SpawnEntity(PortalProto, new MapCoordinates(FirstPosition, firstMap.MapId));
            second = server.EntMan.SpawnEntity(PortalProto, new MapCoordinates(SecondPosition, secondMap.MapId));
            Assert.That(server.EntMan.System<LinkedEntitySystem>().TryLink(first, second), Is.True);
        });

        var mob = await SpawnMobAsync(new Vector2(0.4f, -1f), new Vector2(0f, Speed), firstMap.MapId);

        await Pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            var coordinates = server.EntMan.System<TransformSystem>().GetMapCoordinates(mob);
            var local = InFrameOf(second, coordinates.Position);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(coordinates.MapId, Is.EqualTo(secondMap.MapId));
                Assert.That(local.X, Is.EqualTo(0.4f).Within(0.05f));
                Assert.That(local.Y, Is.GreaterThan(0.5f));
            }
        });
    }

    [Test]
    public async Task TestApproachingWithoutCrossingDoesNotTravel()
    {
        var (first, _, mapId) = await SpawnLinkedPortalsAsync(Angle.Zero);

        var mob = await SpawnMobAsync(new Vector2(0.4f, -1f), new Vector2(0f, Speed), mapId);

        // Close to the line, then stopped well short of it...
        await Pair.RunTicksSync(3);
        await SetVelocityAsync(mob, Vector2.Zero);
        await Pair.RunTicksSync(20);

        await Pair.Server.WaitAssertion(() =>
        {
            var local = InFrameOf(first, Sample(mob).Position);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(local.Y, Is.LessThan(0f), "The mob should still be before the doorway.");
                Assert.That(local.Y, Is.GreaterThan(-1f), "The mob should have moved up to the doorway.");
                Assert.That(local.X, Is.EqualTo(0.4f).Within(0.01f));
            }
        });

        // ...then turned back: still never crossed.
        await SetVelocityAsync(mob, new Vector2(0f, -Speed));
        await Pair.RunTicksSync(10);

        await Pair.Server.WaitAssertion(() =>
        {
            var local = InFrameOf(first, Sample(mob).Position);
            Assert.That(local.Y, Is.LessThan(-1f), "The mob should have walked back away from the doorway.");
        });
    }

    [Test]
    public async Task TestPassingBesideTheDoorwayDoesNotTravel()
    {
        var (first, _, mapId) = await SpawnLinkedPortalsAsync(Angle.Zero);

        // The doorway is one unit long and centred, so this goes past its end, near enough for the sensor to
        //      be tracking it.
        var mob = await SpawnMobAsync(new Vector2(1.3f, -1f), new Vector2(0f, Speed), mapId);

        await Pair.RunTicksSync(30);

        await Pair.Server.WaitAssertion(() =>
        {
            var local = InFrameOf(first, Sample(mob).Position);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(local.X, Is.EqualTo(1.3f).Within(0.05f), "The mob was moved sideways.");
                Assert.That(local.Y, Is.GreaterThan(1f), "The mob should have walked straight on past the doorway's end.");
            }
        });
    }

    [Test]
    public async Task TestControlledMoverKeepsMovingTheSameWayOnScreenAndTurnsItsCamera()
    {
        var server = Pair.Server;
        var (_, second, mapId) = await SpawnLinkedPortalsAsync(new Angle(MathF.PI / 2f));

        EntityUid mob = default;
        await server.WaitPost(() =>
        {
            mob = server.EntMan.SpawnEntity("KsTestTravelMover", new MapCoordinates(new Vector2(0.4f, -1f), mapId));
            var mover = new Entity<InputMoverComponent>(mob, server.EntMan.GetComponent<InputMoverComponent>(mob));
            server.EntMan.System<SharedMoverController>().SetVelocityDirection(mover, Direction.North, subTick: 0, enabled: true);
        });

        await Pair.RunTicksSync(40);

        await server.WaitAssertion(() =>
        {
            var moverSystem = server.EntMan.System<SharedMoverController>();
            var moverComponent = server.EntMan.GetComponent<InputMoverComponent>(mob);
            var local = InFrameOf(second, Sample(mob).Position);

            using (Assert.EnterMultipleScope())
            {
                // The view turned with the crossing, so that the destination looks the same as it did through the doorway.
                Assert.That(Angle.ShortestDistance(moverSystem.GetParentGridAngle(moverComponent), new Angle(MathF.PI / 2f)).Theta,
                    Is.EqualTo(0f).Within(0.01f), "The camera's parent angle did not turn with the crossing.");

                // And holding up still goes the way it did on screen: straight on through the destination, not sideways.
                Assert.That(local.X, Is.EqualTo(0.4f).Within(0.1f), "Holding up no longer moves the way it did before the crossing.");
                Assert.That(local.Y, Is.GreaterThan(0.5f));
            }
        });
    }

    /// <summary>
    ///     A grid of its own, moving as a shuttle does, with floor around its origin as far as
    ///         <paramref name="lastRow"/>.
    /// </summary>
    private EntityUid SpawnMovingGrid(MapId mapId, Vector2 position, Vector2 velocity, int lastRow)
    {
        var entityManager = Pair.Server.EntMan;
        var physicsSystem = entityManager.System<SharedPhysicsSystem>();
        var mapSystem = entityManager.System<SharedMapSystem>();

        var grid = mapSystem.CreateGridEntity(mapId);
        for (var x = -2; x <= 2; x++)
        {
            for (var y = -2; y <= lastRow; y++)
                mapSystem.SetTile(grid, new Vector2i(x, y), new Tile(1));
        }

        entityManager.System<TransformSystem>().SetWorldPosition(grid, position);

        var body = entityManager.GetComponent<PhysicsComponent>(grid);
        physicsSystem.SetBodyType(grid, BodyType.Dynamic, body: body);
        physicsSystem.SetBodyStatus(grid, body, BodyStatus.InAir);
        physicsSystem.SetLinearDamping(grid, body, 0f);
        physicsSystem.SetLinearVelocity(grid, velocity, body: body);
        return grid;
    }

    /// <summary>
    ///     A doorway reaching out over the side of a moving shuttle, and catching up with someone drifting away from it there, is crossed just as if they had
    ///         flown into it, and they leave the linked one as fast as the doorway gained on them.
    /// </summary>
    [Test]
    public async Task TestDoorwayOnAMovingGridCatchesUpWithADriftingMob()
    {
        var server = Pair.Server;
        var entityManager = server.EntMan;
        var testMap = await Pair.CreateTestMap();
        var origin = new Vector2(100f, 0f);

        // Slower than the doorway, but not still: the engine makes no contacts for a sleeping body.
        var drift = new Vector2(0f, 0.5f);

        EntityUid second = default, mob = default;
        await server.WaitPost(() =>
        {
            var grid = SpawnMovingGrid(testMap.MapId, origin, new Vector2(0f, Speed), lastRow: 0);

            // Reaching out past the floor, whose last column ends at three, and it is that end which passes the mob.
            //      Over the floor the mob would be the grid's already, and its velocity relative to it.
            var first = entityManager.SpawnEntity(PortalProto, new EntityCoordinates(grid, 2.9f, 0.5f));
            second = entityManager.SpawnEntity(PortalProto, new MapCoordinates(origin + SecondPosition, testMap.MapId));
            Assert.That(entityManager.System<LinkedEntitySystem>().TryLink(first, second), Is.True);
        });

        mob = await SpawnMobAsync(origin + new Vector2(3.2f, 2.5f), drift, testMap.MapId);
        await Pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            var (position, velocity) = Sample(mob);
            var local = InFrameOf(second, position);

            Assert.That(position.X, Is.GreaterThan(origin.X + 10f), $"The passing doorway did not take the mob through; it is at {position}.");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(local.X, Is.EqualTo(0.3f).Within(0.05f), $"Lateral offset not kept; the mob is at {position}.");
                Assert.That(velocity.Y, Is.EqualTo(drift.Y - Speed).Within(0.4f), "The mob should leave as fast as the doorway gained on it.");
                Assert.That(local.Y, Is.LessThan(-0.2f), $"The mob is not beyond the linked doorway; it is at {position}.");
            }
        });
    }

    /// <summary>
    ///     Out of a doorway at the edge of a moving shuttle's floor, straight into space, a mob keeps the shuttle's
    ///         velocity besides its own, rather than being left behind by it.
    /// </summary>
    [Test]
    public async Task TestComingOutOfAMovingDoorwayIntoSpaceKeepsItsVelocity()
    {
        var server = Pair.Server;
        var entityManager = server.EntMan;
        var testMap = await Pair.CreateTestMap();
        var origin = new Vector2(100f, 0f);
        var gridVelocity = new Vector2(3f, 0f);

        await server.WaitPost(() =>
        {
            var grid = SpawnMovingGrid(testMap.MapId, origin + SecondPosition, gridVelocity, lastRow: 0);
            var first = entityManager.SpawnEntity(PortalProto, new MapCoordinates(origin, testMap.MapId));

            // A hair short of the floor's edge, so that a mob lands past it.
            var second = entityManager.SpawnEntity(PortalProto, new EntityCoordinates(grid, 0.5f, 0.99f));
            Assert.That(entityManager.System<LinkedEntitySystem>().TryLink(first, second), Is.True);
        });

        var mob = await SpawnMobAsync(origin + new Vector2(0f, -1f), new Vector2(0f, Speed), testMap.MapId);
        await Pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            var (position, velocity) = Sample(mob);
            Assert.That(position.X, Is.GreaterThan(origin.X + 10f), $"precondition: the mob should be through; it is at {position}.");
            Assert.That(entityManager.GetComponent<TransformComponent>(mob).GridUid, Is.Null, "precondition: it should be in space");
            Assert.That(Vector2.Distance(velocity, gridVelocity + new Vector2(0f, Speed)), Is.LessThan(0.4f),
                $"The mob should leave with the shuttle's velocity as well as its own; it moves at {velocity}.");
        });
    }

    /// <summary>
    ///     On board a moving shuttle nothing is different: through two of its own doorways, the way on is walked at the
    ///         same speed as before, turned, with none of the shuttle's own velocity in it.
    /// </summary>
    [Test]
    public async Task TestCrossingAboardAMovingGridLeavesItsVelocityOut()
    {
        var server = Pair.Server;
        var entityManager = server.EntMan;
        var testMap = await Pair.CreateTestMap();

        EntityUid grid = default, second = default, mob = default;
        await server.WaitPost(() =>
        {
            grid = SpawnMovingGrid(testMap.MapId, new Vector2(100f, 0f), new Vector2(0f, 10f), lastRow: 6);
            var first = entityManager.SpawnEntity(PortalProto, new EntityCoordinates(grid, 0.5f, 0.5f));
            second = entityManager.SpawnEntity(PortalProto, new EntityCoordinates(grid, 0.5f, 5.5f));
            entityManager.System<TransformSystem>().SetLocalRotation(second, Angle.FromDegrees(90));
            Assert.That(entityManager.System<LinkedEntitySystem>().TryLink(first, second), Is.True);

            mob = entityManager.SpawnEntity("KsTestTravelMob", new EntityCoordinates(grid, 0.5f, -0.5f));
            entityManager.System<SharedPhysicsSystem>().SetLinearVelocity(mob, new Vector2(0f, Speed));
        });

        // Sampled as it comes out, before it leaves the grid.
        var crossed = false;
        for (var tick = 0; tick < 30 && !crossed; tick++)
        {
            await Pair.RunTicksSync(1);
            await server.WaitPost(() =>
                crossed = entityManager.GetComponent<TransformComponent>(mob).LocalPosition.Y > 4f);
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(crossed, Is.True, "The mob did not cross between the shuttle's own doorways.");
            Assert.That(entityManager.GetComponent<TransformComponent>(mob).ParentUid, Is.EqualTo(grid), "precondition: still aboard");
            Assert.That(Vector2.Distance(Sample(mob).Velocity, new Vector2(-Speed, 0f)), Is.LessThan(0.4f),
                $"The shuttle's own velocity got into the mob's: it moves at {Sample(mob).Velocity} on board.");
        });
    }

    #region Player-made portals

    /// <summary>
    ///     Two stock portals, unrotated, made into player portals and linked the way the hand teleporter does it.
    /// </summary>
    private async Task<(EntityUid First, EntityUid Second, MapId MapId)> SpawnPlayerPortalsAsync()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        EntityUid first = default, second = default;
        await server.WaitPost(() =>
        {
            var travelSystem = server.EntMan.System<KsPortalTravelSystem>();
            first = server.EntMan.SpawnEntity("KsTestPlayerPortal", new MapCoordinates(FirstPosition, testMap.MapId));
            travelSystem.MakePlayerPortal(first);
            second = server.EntMan.SpawnEntity("KsTestPlayerPortal", new MapCoordinates(SecondPosition, testMap.MapId));
            travelSystem.MakePlayerPortal(second);

            Assert.That(server.EntMan.System<LinkedEntitySystem>().TryLink(first, second, deleteOnEmptyLinks: true), Is.True);
        });

        return (first, second, testMap.MapId);
    }

    /// <summary>
    ///     The component of <paramref name="offset"/> across <paramref name="direction"/>, which a straight crossing
    ///         keeps and the stock portal's teleport to the linked portal's centre throws away.
    /// </summary>
    private static float Across(Vector2 offset, Vector2 direction)
    {
        var normal = Vector2.Normalize(direction);
        return offset.X * -normal.Y + offset.Y * normal.X;
    }

    [TestCase(1f, 0f)]
    [TestCase(0f, 1f)]
    [TestCase(-0.6f, 0.8f)]
    public async Task TestPlayerPortalIsCrossedStraightFromAnySide(float approachX, float approachY)
    {
        var (_, second, mapId) = await SpawnPlayerPortalsAsync();
        var approach = new Vector2(approachX, approachY);
        var across = new Vector2(-approach.Y, approach.X) * 0.3f;

        // Off-centre, so a teleport to the linked portal's centre would show as the offset going missing.
        var mob = await SpawnMobAsync(FirstPosition + approach * 1.5f + across, -approach * Speed, mapId);

        await Pair.RunTicksSync(30);

        await Pair.Server.WaitAssertion(() =>
        {
            var (position, velocity) = Sample(mob);
            var offset = position - SecondPosition;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(offset.Length(), Is.LessThan(3f), $"The mob did not come out of the linked portal; it is at {position}.");
                Assert.That(Vector2.Dot(offset, approach), Is.LessThan(0f), "The mob came out on the side it went in on.");
                Assert.That(Across(offset, approach), Is.EqualTo(0.3f).Within(0.05f),
                    "The mob was not carried straight through; it lost its offset from the portal's centre.");
                // Direction only: the test map slows the mob a little either way.
                Assert.That(Vector2.Distance(Vector2.Normalize(velocity), -Vector2.Normalize(approach)), Is.LessThan(0.01f),
                    "The mob was turned by the crossing.");
            }
        });
    }

    [Test]
    public async Task TestPlayerPortalIsAStockPortalWhileTheCVarIsOff()
    {
        var (first, _, mapId) = await SpawnPlayerPortalsAsync();

        // Switched off after the portals were made, so this also covers existing portals following the setting.
        await OverrideCVar(Side.Server, Content.Shared._KS14.CCVar.KsCCVars.PortalPlayerViews, false);
        await Pair.Server.WaitAssertion(() =>
            Assert.That(SComp<KsPortalViewComponent>(first).Enabled, Is.False, "The portal did not follow the setting."));

        var mob = await SpawnMobAsync(FirstPosition + new Vector2(1.5f, 0.3f), new Vector2(-Speed, 0f), mapId);

        await Pair.RunTicksSync(30);

        await Pair.Server.WaitAssertion(() =>
        {
            var offset = Sample(mob).Position - SecondPosition;

            // The stock portal puts whatever touches it on the linked portal's centre, so the offset is gone.
            using (Assert.EnterMultipleScope())
            {
                Assert.That(offset.Length(), Is.LessThan(3f), "The stock portal did not teleport the mob.");
                Assert.That(MathF.Abs(offset.Y), Is.LessThan(0.05f), "The mob was carried through as by a view portal.");
            }
        });
    }

    [Test]
    public async Task TestPlayerPortalOpenedUnderfootIsOnlyCrossedOnTheWayBack()
    {
        var (_, _, mapId) = await SpawnPlayerPortalsAsync();

        // Standing on the portal, as whoever opened it with a hand teleporter is, and walking off it.
        var mob = await SpawnMobAsync(FirstPosition, new Vector2(Speed, 0f), mapId);

        await Pair.RunTicksSync(20);

        await Pair.Server.WaitAssertion(() =>
        {
            var position = Sample(mob).Position;
            Assert.That(Vector2.Distance(position, FirstPosition), Is.LessThan(3f),
                $"Walking off the portal it was standing on carried the mob through; it is at {position}.");
        });

        // Back in again.
        await SetVelocityAsync(mob, new Vector2(-Speed, 0f));
        await Pair.RunTicksSync(30);

        await Pair.Server.WaitAssertion(() =>
        {
            var offset = Sample(mob).Position - SecondPosition;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(offset.Length(), Is.LessThan(3f), "Walking back into the portal did not carry the mob through.");
                Assert.That(offset.X, Is.LessThan(0f), "The mob came out on the side it went in on.");
            }
        });
    }

    #endregion

    #region Spawned view portals

    /// <summary>
    ///     A pair of <c>KsViewPortal</c>s spawned and linked as an admin does it, with none of the hand teleporter's
    ///         setup: the doorway still faces whoever walks in, from any side, on a turned grid too.
    /// </summary>
    [Test]
    public async Task TestSpawnedViewPortalIsCrossedFromAnySide(
        [Values(0f, 45f)] float degrees,
        [Values(0, 1, 2, 3)] int side)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        // Turned with the portals, so two of the sides run along a fixed doorway's line, which a walker never crosses.
        var approach = Angle.FromDegrees(degrees + 90 * side).ToVec();
        var across = new Vector2(-approach.Y, approach.X) * 0.3f;

        await server.WaitPost(() =>
        {
            var transformSystem = server.EntMan.System<TransformSystem>();
            var first = server.EntMan.SpawnEntity(AdminPortalProto, new MapCoordinates(FirstPosition, testMap.MapId));
            var second = server.EntMan.SpawnEntity(AdminPortalProto, new MapCoordinates(SecondPosition, testMap.MapId));
            transformSystem.SetWorldRotation(first, Angle.FromDegrees(degrees));
            transformSystem.SetWorldRotation(second, Angle.FromDegrees(degrees));

            Assert.That(server.EntMan.System<KsPortalLinkSystem>().TryLinkExclusive(first, second), Is.True);
        });

        var mob = await SpawnMobAsync(FirstPosition + approach * 1.5f + across, -approach * Speed, testMap.MapId);

        await Pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            var offset = Sample(mob).Position - SecondPosition;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(offset.Length(), Is.LessThan(3f), $"The mob did not come out of the linked portal; it is at {offset} from it.");
                Assert.That(Vector2.Dot(offset, approach), Is.LessThan(0f), "The mob came out on the side it went in on.");
                Assert.That(Across(offset, approach), Is.EqualTo(0.3f).Within(0.05f), "The mob was not carried straight through.");
            }
        });
    }

    #endregion
}
