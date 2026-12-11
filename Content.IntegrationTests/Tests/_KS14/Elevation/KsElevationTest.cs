#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Elevation;
using Content.IntegrationTests.Tests.Movement;
using Content.Shared._KS14.Elevation;
using Content.Shared.Jittering;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._KS14.Elevation;

/// <summary>
///     What is on top of a surface (<see cref="KsElevationSurfaceComponent"/>) stops colliding with it, by how it got
///         there; a mob on top is drawn raised on the client.
/// </summary>
[TestOf(typeof(KsSharedElevationSystem))]
public sealed class KsElevationTest : MovementTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsElevationTestTable
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        mask:
        - TableMask
        layer:
        - TableLayer
  - type: KsElevationSurface
    height: 6

- type: entity
  id: KsElevationTestSteps
  components:
  - type: Transform
    anchored: true
  - type: KsElevationSurface
    height: 6
    steps: true
    ramp: true
    rampStart: 0

- type: entity
  id: KsElevationTestWall
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        mask:
        - FullTileMask
        layer:
        - WallLayer
  - type: KsElevationSurface
    height: 8
    solid: true

- type: entity
  id: KsElevationTestWallDiagonal
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PolygonShape
            vertices:
            - ""-0.5,-0.5""
            - ""0.5,0.5""
            - ""0.5,-0.5""
        mask:
        - FullTileMask
        layer:
        - WallLayer
  - type: KsElevationSurface
    height: 8
    solid: true

- type: entity
  id: KsElevationTestItem
  components:
  - type: Item
  - type: Pullable
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.2
        density: 20
        mask:
        - ItemMask
";

    private readonly string _table = "KsElevationTestTable";
    private readonly string _steps = "KsElevationTestSteps";
    private readonly string _wall = "KsElevationTestWall";
    private readonly string _diagonalWall = "KsElevationTestWallDiagonal";
    private readonly string _item = "KsElevationTestItem";

    private bool ServerAbove(EntityUid uid, EntityUid surfaceUid)
    {
        return SEntMan.TryGetComponent(uid, out KsElevationComponent? elevationComponent) &&
               Enumerable.Contains(elevationComponent.Above, surfaceUid);
    }

    private float ServerHeight(EntityUid uid)
    {
        return SEntMan.GetComponentOrNull<KsElevationComponent>(uid)?.Height ?? 0f;
    }

    private Vector2 ServerWorldPosition(EntityUid uid) => Transform.GetWorldPosition(uid);

    private async Task<T> OnServer<T>(Func<T> read)
    {
        var value = default(T)!;
        await Server.WaitPost(() => value = read());
        return value;
    }

    /// <summary>
    ///     Puts the player at <paramref name="coordinates"/> the way a teleport does, waking it so its contacts follow.
    /// </summary>
    private async Task PutPlayer(EntityCoordinates coordinates)
    {
        await Server.WaitPost(() =>
        {
            // On the grid, as a teleport there leaves it: one onto the map would only join the grid as physics next moves it.
            Transform.SetCoordinates(SPlayer, Transform.WithEntityId(coordinates, MapData.Grid));
            SEntMan.System<SharedPhysicsSystem>().WakeBody(SPlayer);
        });
        await RunTicks(5);
    }

    /// <summary>
    ///     An item spawned inside a wall is on top of it: the wall doesn't push it out, and it can be pulled out, after
    ///         which it is off it.
    /// </summary>
    [Test]
    public async Task ItemPutIntoAWallStaysAndIsPulledOut()
    {
        var wallUid = await SpawnEntity(_wall, ToServer(TargetCoords));
        var itemUid = await SpawnEntity(_item, ToServer(TargetCoords).Offset(new Vector2(-0.1f, 0f)));
        var startPosition = Vector2.Zero;
        await Server.WaitPost(() => startPosition = ServerWorldPosition(itemUid));
        await RunTicks(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerAbove(itemUid, wallUid), Is.True, "an item put into a wall is on top of it");
            Assert.That(Vector2.Distance(ServerWorldPosition(itemUid), startPosition), Is.LessThan(0.01f),
                "and isn't pushed out of it");
        });

        await Server.WaitPost(() =>
            Assert.That(SEntMan.System<PullingSystem>().TryStartPull(SPlayer, itemUid), Is.True, "precondition: pulling it"));
        await Move(DirectionFlag.West, 0.6f);
        await RunTicks(20);

        await Server.WaitAssertion(() =>
        {
            var wallX = ServerWorldPosition(wallUid).X;
            Assert.That(ServerWorldPosition(itemUid).X, Is.LessThan(wallX - 0.5f), "pulled out of the wall's tile");
            Assert.That(ServerAbove(itemUid, wallUid), Is.False, "out of the wall, off it");
        });
    }

    /// <summary>
    ///     A mob walking into a table from the floor is stopped by it, also one that was up on another table before.
    /// </summary>
    [Test]
    public async Task MobWalkingIntoATableCollides()
    {
        var tableUid = await SpawnEntity(_table, ToServer(TargetCoords));
        var otherTableUid = await SpawnEntity(_table, ToServer(PlayerCoords).Offset(new Vector2(-1f, 0f)));
        await RunTicks(5);

        await PutPlayer(ToServer(PlayerCoords).Offset(new Vector2(-1f, 0f)));
        await Server.WaitAssertion(() =>
            Assert.That(ServerAbove(SPlayer, otherTableUid), Is.True, "precondition: put up on the other table"));
        await PutPlayer(ToServer(PlayerCoords));
        await Server.WaitAssertion(() =>
            Assert.That(ServerHeight(SPlayer), Is.Zero, "precondition: back on the floor"));

        await Move(DirectionFlag.East, 0.6f);
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            var tableX = ServerWorldPosition(tableUid).X;
            Assert.That(ServerWorldPosition(SPlayer).X, Is.LessThan(tableX - 0.5f), "stopped at the table's edge");
            Assert.That(ServerAbove(SPlayer, tableUid), Is.False, "not on it");
        });
    }

    /// <summary>
    ///     A mob walks up steps onto the table beside them and off its far side, and its client predicts the same.
    /// </summary>
    [Test]
    public async Task MobWalksUpStepsOntoATableAndOff()
    {
        var stepsUid = await SpawnEntity(_steps, ToServer(PlayerCoords));
        var tableUid = await SpawnEntity(_table, ToServer(TargetCoords));
        // Rising towards the table, east.
        await Server.WaitPost(() => Transform.SetLocalRotation(stepsUid, Direction.East.ToAngle()));
        await RunTicks(5);
        await Server.WaitAssertion(() =>
            Assert.That(Transform.GetWorldRotation(stepsUid).ToWorldVec().X, Is.GreaterThan(0.99f),
                "precondition: the steps rise east"));

        await AssertClientAgrees(tableUid, "on the steps");

        // Short steps, until it is on the table.
        for (var i = 0; i < 20 && !await OnServer(() => ServerAbove(SPlayer, tableUid)); i++)
        {
            await Move(DirectionFlag.East, 0.1f);
        }

        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerAbove(SPlayer, tableUid), Is.True, "walked from the steps onto the table");
            Assert.That(ServerHeight(SPlayer),
                Is.EqualTo(SEntMan.GetComponent<KsElevationSurfaceComponent>(tableUid).Height),
                "as high as the table");
        });
        await AssertClientAgrees(tableUid, "on the table");

        // Off the far side, onto the floor.
        var tableEastEdge = await OnServer(() => ServerWorldPosition(tableUid).X + 0.5f);
        for (var i = 0; i < 20 && await OnServer(() => ServerWorldPosition(SPlayer).X) < tableEastEdge + 0.5f; i++)
        {
            await Move(DirectionFlag.East, 0.1f);
        }

        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerWorldPosition(SPlayer).X, Is.GreaterThan(tableEastEdge + 0.4f), "precondition: off the table");
            Assert.That(ServerAbove(SPlayer, tableUid), Is.False, "off the table");
            Assert.That(ServerHeight(SPlayer), Is.Zero, "on the floor");
        });
        await AssertClientAgrees(tableUid, "on the floor");
    }

    /// <summary>
    ///     The client's predicted elevation of its own mob is the server's.
    /// </summary>
    private async Task AssertClientAgrees(EntityUid serverTableUid, string where)
    {
        var serverAbove = new List<NetEntity>();
        var serverHeight = 0f;
        await Server.WaitPost(() =>
        {
            if (SEntMan.TryGetComponent(SPlayer, out KsElevationComponent? elevationComponent))
            {
                serverAbove = elevationComponent.Above.Select(uid => SEntMan.GetNetEntity(uid)).ToList();
                serverHeight = elevationComponent.Height;
            }
        });

        await Client.WaitAssertion(() =>
        {
            var clientAbove = new List<NetEntity>();
            var clientHeight = 0f;
            if (CEntMan.TryGetComponent(CPlayer, out KsElevationComponent? elevationComponent))
            {
                clientAbove = elevationComponent.Above.Select(uid => CEntMan.GetNetEntity(uid)).ToList();
                clientHeight = elevationComponent.Height;
            }

            Assert.That(clientAbove, Is.EquivalentTo(serverAbove), $"{where}: the client is on top of what the server is");
            Assert.That(clientHeight, Is.EqualTo(serverHeight), $"{where}: and as high");
            Assert.That(clientAbove.Contains(SEntMan.GetNetEntity(serverTableUid)),
                Is.EqualTo(serverAbove.Contains(SEntMan.GetNetEntity(serverTableUid))), $"{where}: the table agrees");
        });
    }

    /// <summary>
    ///     A mob put on the open half of a diagonal wall's tile is not in the wall, and can't walk through its solid half.
    ///         Put with its middle in the solid half, it is.
    /// </summary>
    [Test]
    public async Task MobPutBesideADiagonalWallCantWalkThroughIt()
    {
        var wallUid = await SpawnEntity(_diagonalWall, ToServer(TargetCoords));
        await RunTicks(5);

        // The solid half is below the line y = x through the tile's middle.
        await PutPlayer(ToServer(TargetCoords).Offset(new Vector2(-0.2f, 0.2f)));
        await Server.WaitAssertion(() =>
            Assert.That(ServerAbove(SPlayer, wallUid), Is.False, "beside the solid half is not in it"));

        // Straight into the solid half.
        await Move(DirectionFlag.South | DirectionFlag.East, 0.6f);
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var relative = ServerWorldPosition(SPlayer) - ServerWorldPosition(wallUid);
            Assert.That(relative.Y, Is.GreaterThan(relative.X), "stopped by the solid half");
            Assert.That(ServerAbove(SPlayer, wallUid), Is.False, "and not in it");
        });

        await PutPlayer(ToServer(TargetCoords).Offset(new Vector2(0.25f, -0.25f)));
        await Server.WaitAssertion(() =>
            Assert.That(ServerAbove(SPlayer, wallUid), Is.True,
                $"put with its middle in the solid half, it is in it (at {ServerWorldPosition(SPlayer) - ServerWorldPosition(wallUid)} " +
                $"from the wall, parent {SEntMan.GetComponent<TransformComponent>(SPlayer).ParentUid}, grid {SEntMan.GetComponent<TransformComponent>(SPlayer).GridUid}, " +
                $"above {string.Join(",", SEntMan.GetComponentOrNull<KsElevationComponent>(SPlayer)?.Above ?? new())})"));
    }

    /// <summary>
    ///     A jitter that starts on a table saves the mob's offset without the lift, so when it ends after the mob is off
    ///         the table it doesn't leave the mob drawn that much higher.
    /// </summary>
    /// <remarks>
    ///     The test mob's offset also creeps by a little every tick on its own, so each offset is compared with one
    ///         taken a few ticks before at most, within half the lift.
    /// </remarks>
    [Test]
    public async Task JitterOnATableLeavesNoLiftBehind()
    {
        var tableUid = await SpawnEntity(_table, ToServer(TargetCoords));
        await RunTicks(5);

        var tolerance = await OnServer(() =>
            SEntMan.GetComponent<KsElevationSurfaceComponent>(tableUid).Height / EyeManager.PixelsPerMeter / 2f);

        await PutPlayer(ToServer(TargetCoords));
        await RunTicks(30);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.TryGetComponent(CPlayer, out KsElevationLiftComponent? liftComponent) && liftComponent.Height > 0f,
                Is.True, "precondition: drawn raised on the table"));

        // Its offset without the lift, just before the jitter starts.
        var unlifted = Vector2.Zero;
        await Client.WaitPost(() => unlifted = CEntMan.GetComponent<SpriteComponent>(CPlayer).Offset -
                                               CEntMan.GetComponent<KsElevationLiftComponent>(CPlayer).AppliedOffset);

        await Server.WaitPost(() => SEntMan.System<SharedJitteringSystem>().AddJitter(SPlayer));
        var startOffset = (Vector2?) null;
        for (var i = 0; i < 10 && startOffset == null; i++)
        {
            await RunTicks(1);
            await Client.WaitPost(() =>
            {
                if (CEntMan.TryGetComponent(CPlayer, out JitteringComponent? jitteringComponent))
                    startOffset = jitteringComponent.StartOffset;
            });
        }

        Assert.That(startOffset, Is.Not.Null, "precondition: jittering");
        Assert.That(Vector2.Distance(startOffset!.Value, unlifted), Is.LessThan(tolerance),
            $"the jitter saved {startOffset}, the offset with the lift, not {unlifted}");

        await PutPlayer(ToServer(PlayerCoords).Offset(new Vector2(-1f, 0f)));
        await RunTicks(30);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.HasComponent<KsElevationLiftComponent>(CPlayer), Is.False, "precondition: lowered off the table"));

        await Server.WaitPost(() => SEntMan.RemoveComponent<JitteringComponent>(SPlayer));
        var stopped = false;
        for (var i = 0; i < 20 && !stopped; i++)
        {
            await RunTicks(1);
            await Client.WaitPost(() => stopped = !CEntMan.HasComponent<JitteringComponent>(CPlayer));
        }

        Assert.That(stopped, Is.True, "precondition: the jitter ended on the client");
        await RunTicks(2);
        await Client.WaitAssertion(() =>
        {
            var offset = CEntMan.GetComponent<SpriteComponent>(CPlayer).Offset;
            Assert.That(Vector2.Distance(offset, startOffset!.Value), Is.LessThan(tolerance),
                $"the jitter ended at {offset}, not where it started, {startOffset}");
        });
    }

    /// <summary>
    ///     A mob already on a table when this client is told of it is drawn at the table's height at once, not seen to
    ///         climb.
    /// </summary>
    [Test]
    public async Task MobAlreadyOnATableIsNotSeenToClimb()
    {
        var tableUid = await SpawnEntity(_table, ToServer(TargetCoords));
        await RunTicks(5);

        var mobUid = await SpawnEntity(PlayerPrototype, ToServer(TargetCoords));
        var height = await OnServer(() => ServerHeight(mobUid));
        Assert.That(await OnServer(() => ServerAbove(mobUid, tableUid)) && height > 0f, Is.True,
            "precondition: spawned on top of the table");

        var seen = false;
        for (var i = 0; i < 10 && !seen; i++)
        {
            await RunTicks(1);
            await Client.WaitPost(() =>
            {
                if (!CEntMan.TryGetEntity(SEntMan.GetNetEntity(mobUid), out var clientUid) ||
                    !CEntMan.TryGetComponent(clientUid, out KsElevationLiftComponent? liftComponent))
                {
                    return;
                }

                seen = true;
                Assert.That(liftComponent.Height, Is.EqualTo(height), "drawn at the table's height the first frame it is seen");
            });
        }

        Assert.That(seen, Is.True, "the client was told of the mob, drawn raised");
    }
}
