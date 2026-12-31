#nullable enable
using System;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Shared.Interaction;
using Content.Shared.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     An NPC that moves until it has a line to where it is going (<see cref="NPCSteeringComponent.ArriveOnLineOfSight"/>) walks on
///         when it is in range and has none. It used to be given a path that ended on the tile it stood on, be done with it at
///         once and ask again, for good.
/// </summary>
[TestFixture]
[TestOf(typeof(NPCSteeringSystem))]
public sealed class KsNpcSteeringLineOfSightTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Walker = "KsSteeringSightTestWalker";
    private const string Turret = "KsSteeringSightTestTurret";
    private const string Post = "KsSteeringSightTestPost";

    /// <summary>
    ///     Everything here is well within it.
    /// </summary>
    private const float Range = 6f;

    private static readonly Vector2i Min = new(-6, -6);
    private static readonly Vector2i Max = new(6, 6);

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  parent: {LonerMob}
  id: {Walker}
  components:
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier

- type: entity
  parent: {TestWall}
  id: {Turret}

# In the corner of its tile: in the way of a line from one side of the tile next to it, and not from its middle.
- type: entity
  parent: {TestWall}
  id: {Post}
  components:
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: ""-0.3,0.1,0,0.47""
        density: 1000
        mask:
        - FullTileMask
        layer:
        - WallLayer
";

    /// <summary>
    ///     A wall between it and its goal, with a way round.
    /// </summary>
    /// <param name="lineOfFire">Whether it is a shot that it wants.</param>
    /// <param name="turret">Whether the goal is something solid, which no path goes into.</param>
    [Test]
    public async Task WalksOnToWhereItHasALine([Values] bool lineOfFire, [Values] bool turret)
    {
        var gridUid = await MakeScene(uid =>
        {
            for (var y = -2; y <= 2; y++)
            {
                SpawnAt(SEntMan, TestWall, uid, 0, y);
            }
        });

        var status = await Walk(gridUid, new Vector2(-1.5f, 0.5f), new Vector2i(2, 0), turret, lineOfFire, limit: 20f);

        Assert.That(status, Is.EqualTo(SteeringStatus.InRange), "in range but with a wall in between, it never got to where it had a line");
    }

    /// <summary>
    ///     Its line is from the middle of the last tile, and it comes in at the corner of that.
    /// </summary>
    [Test]
    public async Task WalksToTheMiddleOfTheLastTileForItsLine()
    {
        var gridUid = await MakeScene(uid => SpawnAt(SEntMan, Post, uid, 1, 0));

        var status = await Walk(gridUid, new Vector2(1.9f, 1.1f), Vector2i.Zero, turret: true, lineOfFire: true, limit: 10f);

        Assert.That(status, Is.EqualTo(SteeringStatus.InRange), "it stopped at the edge of its last tile, where it has no line, short of the middle, where it has");
    }

    /// <summary>
    ///     With no line from anywhere, it goes as near as it can, and then says so rather than stand there for good.
    /// </summary>
    [Test]
    public async Task GivesUpWithNoLineFromAnywhere()
    {
        // The goal is inside a wall, and not the wall itself.
        var gridUid = await MakeScene(uid => SpawnAt(SEntMan, TestWall, uid, 0, 0));

        var status = await Walk(gridUid, new Vector2(3.5f, 0.5f), Vector2i.Zero, turret: false, lineOfFire: false, limit: 15f);

        Assert.That(status, Is.EqualTo(SteeringStatus.NoPath), "it stands next to the wall for good, still moving as far as anyone asking can tell");
    }

    private async Task<EntityUid> MakeScene(Action<EntityUid> furnish)
    {
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(SEntMan, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid, Min, Max).Owner;
            GiveGravity(SEntMan, gridUid);
            furnish(gridUid);
        });

        return gridUid;
    }

    /// <summary>
    ///     Walks from <paramref name="start"/> to <paramref name="goalTile"/>, and returns how it went after
    ///         <paramref name="limit"/> seconds at most.
    /// </summary>
    private async Task<SteeringStatus> Walk(EntityUid gridUid, Vector2 start, Vector2i goalTile, bool turret, bool lineOfFire, float limit)
    {
        EntityUid walkerUid = default;
        var goal = new EntityCoordinates(gridUid, goalTile + new Vector2(0.5f, 0.5f));

        await Server.WaitPost(() =>
        {
            if (turret)
                goal = new EntityCoordinates(SpawnAt(SEntMan, Turret, gridUid, goalTile.X, goalTile.Y), Vector2.Zero);
        });

        await WaitForNavmesh(Pair, gridUid, Min, Max);
        await WaitForNavmeshSettled(Pair, gridUid);

        await Server.WaitAssertion(() =>
        {
            walkerUid = SEntMan.SpawnEntity(Walker, new EntityCoordinates(gridUid, start));
            Assert.That(HasLine(walkerUid, goal), Is.False, "the test needs it to start without a line to its goal");

            SEntMan.EnsureComponent<ActiveNPCComponent>(walkerUid);
            var steeringComponent = SEntMan.System<NPCSteeringSystem>().Register(walkerUid, goal);
            steeringComponent.Range = Range;
            steeringComponent.ArriveOnLineOfSight = true;
            steeringComponent.KsArriveOnLineOfFire = lineOfFire;
        });

        var status = SteeringStatus.Moving;
        var giveUpAt = SGameTiming.CurTime + TimeSpan.FromSeconds(limit);
        while (status == SteeringStatus.Moving && SGameTiming.CurTime < giveUpAt)
        {
            await Pair.RunTicksSync(5);
            await Server.WaitPost(() => status = SEntMan.GetComponent<NPCSteeringComponent>(walkerUid).Status);
        }

        if (status == SteeringStatus.InRange)
            await Server.WaitAssertion(() => Assert.That(HasLine(walkerUid, goal), "it says it has arrived, with no line to its goal"));

        return status;
    }

    private bool HasLine(EntityUid walkerUid, EntityCoordinates goal)
    {
        return SEntMan.System<SharedInteractionSystem>()
            .InRangeUnobstructed(walkerUid, goal, range: Range + 2f, predicate: uid => uid == goal.EntityId);
    }
}
