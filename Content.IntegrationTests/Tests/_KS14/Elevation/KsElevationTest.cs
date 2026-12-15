#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Elevation;
using Content.Client._KS14.Sprite;
using Content.IntegrationTests.Tests.Movement;
using Content.Shared._KS14.Elevation;
using Content.Shared.Jittering;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Client.GameObjects;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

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
    kind: Steps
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
    kind: Solid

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
    kind: Solid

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

# A mob with nothing else writing its sprite's offset (a live mob floats while weightless, which the jitter test would see).
- type: entity
  id: KsElevationTestMob
  components:
  - type: Sprite
    noRot: true
  - type: Eye
  - type: MindContainer
  - type: Physics
    bodyType: KinematicController
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        density: 50
        mask:
        - MobMask
        layer:
        - MobLayer
  - type: GravityAffected
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier
  - type: MobState
  - type: Climbing
  - type: Hands
    hands:
      hand_right:
        location: Right
    sortedHands:
    - hand_right
  - type: ComplexInteraction
  - type: Puller
";

    protected override string PlayerPrototype => "KsElevationTestMob";

    private readonly EntProtoId _table = "KsElevationTestTable";
    private readonly EntProtoId _steps = "KsElevationTestSteps";
    private readonly EntProtoId _wall = "KsElevationTestWall";
    private readonly EntProtoId _diagonalWall = "KsElevationTestWallDiagonal";
    private readonly EntProtoId _item = "KsElevationTestItem";

    /// <summary>
    ///     How far ahead of the server the client predicts, standing in for latency.
    /// </summary>
    private const int PredictedAheadTicks = 8;

    private bool ServerAbove(EntityUid uid, EntityUid surfaceUid)
    {
        return SEntMan.TryGetComponent(uid, out KsElevationComponent? elevationComponent) &&
               Enumerable.Contains(elevationComponent.Above, surfaceUid);
    }

    private bool ClientAbove(EntityUid uid, EntityUid surfaceUid)
    {
        return CEntMan.TryGetComponent(uid, out KsElevationComponent? elevationComponent) &&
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

    [Test]
    public async Task DeletingSurfaceClearsReferencesBeforeNextTick()
    {
        var table = await SpawnEntity(_table, ToServer(TargetCoords));
        await PutPlayer(ToServer(TargetCoords));
        var clientTable = ToClient(SEntMan.GetNetEntity(table));

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerAbove(SPlayer, table), Is.True, "precondition: player is on the table");
            SEntMan.DeleteEntity(table);
            Assert.That(ServerAbove(SPlayer, table), Is.False, "deleted surfaces cannot remain in network state");
        });
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientAbove(CPlayer, clientTable), Is.False, "the client no longer refers to the table");
            Assert.That(CEntMan.GetComponent<KsElevationComponent>(CPlayer).Height, Is.Zero, "the client is back on the floor");
        });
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
    ///     A mob walks up steps onto the table beside them and off its far side.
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
    }

    /// <summary>
    ///     Walking up steps onto a table and off its far side, the client predicts its own mob onto the table and off it
    ///         on the ticks the server puts it there, ahead of the server's word, and never drops it in between. The
    ///         client predicts well ahead, as with real latency, so each tick resets what it predicted and predicts it
    ///         again.
    /// </summary>
    [Test]
    public async Task ClientPredictsSteppingOntoTheTable()
    {
        var stepsUid = await SpawnEntity(_steps, ToServer(PlayerCoords));
        var tableUid = await SpawnEntity(_table, ToServer(TargetCoords));
        // Rising towards the table, east.
        await Server.WaitPost(() => Transform.SetLocalRotation(stepsUid, Direction.East.ToAngle()));

        var clientConfiguration = Client.ResolveDependency<IConfigurationManager>();
        var clientTiming = Client.ResolveDependency<IGameTiming>();
        var tickBiasBefore = 0;
        await Client.WaitPost(() =>
        {
            tickBiasBefore = clientConfiguration.GetCVar(CVars.NetPredictTickBias);
            clientConfiguration.SetCVar(CVars.NetPredictTickBias, PredictedAheadTicks);
        });

        // Long enough for the client to settle that far ahead.
        await RunTicks(STiming.TickRate);
        var clientTableUid = ToClient(SEntMan.GetNetEntity(tableUid));

        // On the table or not, by tick: on the client, what it predicted the first time it ran that tick.
        var clientOnTable = new SortedDictionary<uint, bool>();
        var serverOnTable = new SortedDictionary<uint, bool>();
        var clientFirst = false;
        var serverWasOn = false;
        var serverOffFor = 0;
        try
        {
            await SetMovementKey(DirectionFlag.East, BoundKeyState.Down);
            for (var i = 0; i < STiming.TickRate * 4 && serverOffFor <= PredictedAheadTicks + 2; i++)
            {
                await RunTicks(1);
                var onServer = false;
                var onClient = false;
                await Server.WaitPost(() =>
                {
                    onServer = ServerAbove(SPlayer, tableUid);
                    serverOnTable.TryAdd(STiming.CurTick.Value, onServer);
                });
                await Client.WaitPost(() =>
                {
                    onClient = ClientAbove(CPlayer, clientTableUid);
                    clientOnTable.TryAdd(clientTiming.CurTick.Value, onClient);
                });

                if (onClient && !serverWasOn)
                    clientFirst = true;

                serverWasOn |= onServer;
                if (serverWasOn && !onServer)
                    serverOffFor++;
            }
        }
        finally
        {
            // The server acknowledges an input a tick bias after the client sent it: none left in flight for the next test.
            await SetMovementKey(DirectionFlag.East, BoundKeyState.Up);
            await RunTicks(PredictedAheadTicks + 2);
            await Client.WaitPost(() => clientConfiguration.SetCVar(CVars.NetPredictTickBias, tickBiasBefore));
        }

        var serverOn = FirstTick(serverOnTable, true, 0);
        var serverOff = serverOn == null ? null : FirstTick(serverOnTable, false, serverOn.Value);
        Assert.That(serverOn, Is.Not.Null, "precondition: the server put it on the table");
        Assert.That(serverOff, Is.Not.Null, "precondition: and off it");

        // Input reaches the server on the tick the client ran it, so only a tick either way of rounding.
        static bool WithinATick(uint? clientTick, uint serverTick)
        {
            return clientTick is { } tick && Math.Abs((long)tick - serverTick) <= 1;
        }

        var clientOn = FirstTick(clientOnTable, true, 0);
        var clientOff = clientOn == null ? null : FirstTick(clientOnTable, false, clientOn.Value);
        Assert.Multiple(() =>
        {
            Assert.That(clientFirst, Is.True, "the client predicts it onto the table before the server says so");
            Assert.That(WithinATick(clientOn, serverOn!.Value), Is.True,
                $"the client predicts it onto the table on the server's tick, {serverOn}, not {clientOn}");
            Assert.That(WithinATick(clientOff, serverOff!.Value), Is.True,
                $"and off it on the server's tick, {serverOff}, not {clientOff}");
        });

        foreach (var (tick, onTable) in clientOnTable)
        {
            if (tick < clientOn!.Value)
                continue;

            Assert.That(onTable, Is.EqualTo(tick < clientOff!.Value),
                $"the client predicted it {(onTable ? "on" : "off")} the table at tick {tick}, between on at {clientOn} and off at {clientOff}");
        }
    }

    /// <summary>
    ///     The first tick after <paramref name="after"/> whose value is <paramref name="value"/>.
    /// </summary>
    private static uint? FirstTick(SortedDictionary<uint, bool> byTick, bool value, uint after)
    {
        foreach (var (tick, tickValue) in byTick)
        {
            if (tick > after && tickValue == value)
                return tick;
        }

        return null;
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
            Assert.That(ServerAbove(SPlayer, wallUid), Is.True, "put with its middle in the solid half, it is in it"));
    }

    /// <summary>
    ///     A jitter that starts on a table saves the mob's offset without the lift, so when it ends after the mob is off
    ///         the table it doesn't leave the mob drawn that much higher.
    /// </summary>
    [Test]
    public async Task JitterOnATableLeavesNoLiftBehind()
    {
        var tableUid = await SpawnEntity(_table, ToServer(TargetCoords));
        await RunTicks(5);

        await PutPlayer(ToServer(TargetCoords));
        await RunTicks(30);

        // Its offset without the lift, just before the jitter starts.
        var unlifted = Vector2.Zero;
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetComponent(CPlayer, out KsSpriteFrameOffsetComponent? frameOffsetComponent) &&
                        frameOffsetComponent.Applied.Y > 0f,
                Is.True, "precondition: drawn raised on the table");
            unlifted = CEntMan.GetComponent<SpriteComponent>(CPlayer).Offset - frameOffsetComponent!.Applied;
        });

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
        Assert.That(Vector2.Distance(startOffset!.Value, unlifted), Is.LessThan(OffsetTolerance),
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
            Assert.That(Vector2.Distance(offset, startOffset!.Value), Is.LessThan(OffsetTolerance),
                $"the jitter ended at {offset}, not where it started, {startOffset}");
        });
    }

    /// <summary>
    ///     How far apart two sprite offsets meant to be the same may be: float error, nothing more.
    /// </summary>
    private const float OffsetTolerance = 1e-4f;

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

    /// <summary>
    ///     A surface deleted after its tile's refresh has run for the tick is still listed when the state goes out: it
    ///         is left out of it, not sent as an entity that no longer exists, which the server logs as an error.
    /// </summary>
    [Test]
    public async Task SurfaceDeletedUnderAMobIsNotSent()
    {
        var tableUid = await SpawnEntity(_table, ToServer(TargetCoords));
        await RunTicks(5);
        await PutPlayer(ToServer(TargetCoords));
        Assert.That(await OnServer(() => ServerAbove(SPlayer, tableUid)), Is.True, "precondition: on top of the table");

        // A queued deletion is carried out at the end of the tick, after KsElevationSystem.Update and before the
        //      state is sent, so the refresh it queues runs a tick later; dirtied, the component is sent that tick.
        await Server.WaitPost(() =>
        {
            SEntMan.QueueDeleteEntity(tableUid);
            SEntMan.Dirty(SPlayer, SEntMan.GetComponent<KsElevationComponent>(SPlayer));
        });
        await RunTicks(5);

        await Server.WaitAssertion(() => Assert.That(ServerHeight(SPlayer), Is.Zero, "refreshed off the deleted table"));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<KsElevationComponent>(CPlayer).Above, Is.Empty, "and the client is told so"));
    }
}
