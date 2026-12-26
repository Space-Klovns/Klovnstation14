#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Actions;
using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Standing;
using Content.Shared.Throwing;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Where <see cref="DiveOperator"/> lands: never on a danger the diver avoids, nor in a hole in the floor.
/// </summary>
public sealed class KsNpcDiveLandingTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Diver = "KsDiveLandingTestDiver";
    private const string DiveAction = "KsDiveLandingTestDiveAction";
    private const string Fire = "KsDiveLandingTestFire";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsDiveLandingTestDiver
  components:
  - type: StandingState
  - type: Actions
  - type: JumpAbility
    action: KsDiveLandingTestDiveAction
    canCollide: false
    punishKnockdown: null
  - type: NpcAvoidsTileDanger
    dangers: Fire

- type: entity
  parent: BaseAction
  id: KsDiveLandingTestDiveAction
  components:
  - type: Action
  - type: TargetAction
  - type: WorldTargetAction
    event: !type:KsGravityJumpWorldEvent

- type: entity
  id: KsDiveLandingTestFire
  components:
  - type: NpcTileDanger
    dangers: Fire
";

    public enum Ahead
    {
        Floor,
        Fire,
        Hole,
        FireFromWithinFire,
        FireAllRoundFromWithinFire,
    }

    /// <summary>
    ///     The dive goes straight at its destination over plain floor. With a fire, or a hole, where that would land, it turns
    ///         aside and lands clear, already in a fire or not. In a fire with no way out of it, it dives through it all the
    ///         same: it could not get out of a big one else.
    /// </summary>
    [TestCase(Ahead.Floor, true)]
    [TestCase(Ahead.Fire, false)]
    [TestCase(Ahead.Hole, false)]
    [TestCase(Ahead.FireFromWithinFire, false)]
    [TestCase(Ahead.FireAllRoundFromWithinFire, true)]
    public async Task TestDiveLandsClearOfDanger(Ahead ahead, bool straight)
    {
        var (entManager, gridUid) = await SetUpGrid();
        var diveOperator = new DiveOperator { Id = DiveAction };
        var tiles = GetStraightLandingTiles(diveOperator);
        var blackboard = await SpawnDiver(entManager, gridUid, diveOperator);

        await Server.WaitPost(() =>
        {
            if (ahead == Ahead.FireFromWithinFire)
                SpawnAt(entManager, Fire, gridUid, 0, 0);

            if (ahead == Ahead.FireAllRoundFromWithinFire)
            {
                SpawnFireAhead(entManager, gridUid, fromX: 0);
                return;
            }

            foreach (var tile in tiles)
            {
                if (ahead == Ahead.Hole)
                    entManager.System<SharedMapSystem>().SetTile(gridUid, entManager.GetComponent<MapGridComponent>(gridUid), tile, Tile.Empty);
                else if (ahead != Ahead.Floor)
                    SpawnAt(entManager, Fire, gridUid, tile.X, tile.Y);
            }
        });

        if (ahead is not (Ahead.Floor or Ahead.Hole))
            await WaitForFire(entManager, gridUid, tiles[0]);

        await Server.WaitAssertion(() =>
        {
            var landing = PlanDive(diveOperator, blackboard);
            Assert.That(landing, Is.Not.Null, "there is a way to dive");
            Assert.That(tiles.Contains(landing!.Value.Position.Floored()), Is.EqualTo(straight), $"it landed at {landing.Value.Position}");
        });
    }

    /// <summary>
    ///     A fire that starts where it was going to land after the dive was planned, and everywhere else it could: no dive.
    /// </summary>
    [Test]
    public async Task TestDangerSincePlanningCallsTheDiveOff()
    {
        var (entManager, gridUid) = await SetUpGrid();
        var diveOperator = new DiveOperator { Id = DiveAction };
        var blackboard = await SpawnDiver(entManager, gridUid, diveOperator);

        await Server.WaitAssertion(() =>
        {
            var landing = PlanDive(diveOperator, blackboard);
            Assert.That(landing, Is.Not.Null, "nothing is in the way of it yet");
            blackboard.SetValue(diveOperator.Key, landing!.Value);

            SpawnFireAhead(entManager, gridUid, fromX: 1);
        });

        await WaitForFire(entManager, gridUid, new Vector2i(6, 5));

        await Server.WaitAssertion(() =>
            Assert.That(diveOperator.Update(blackboard, 0f), Is.EqualTo(HTNOperatorStatus.Failed), "it dived into the fire"));
    }

    /// <summary>
    ///     A dive at a run flies the way it was checked for, not off to the side the diver was running to. One
    ///         that is down cannot jump, and slides on as it was.
    /// </summary>
    [TestCase(true, 0f, 5f)]
    [TestCase(true, 5f, 0f)]
    [TestCase(false, 0f, 5f)]
    public async Task TestDiveAtARunGoesWhereItWasPlanned(bool standing, float runningX, float runningY)
    {
        var running = new Vector2(runningX, runningY);
        const float tolerance = 0.25f;
        const float landingTolerance = 0.7f; // two ticks of a dive

        var (entManager, gridUid) = await SetUpGrid();
        await Server.WaitPost(() => GiveGravity(entManager, gridUid));

        var diveOperator = new DiveOperator { Id = DiveAction };
        var blackboard = await SpawnDiver(entManager, gridUid, diveOperator);
        var diverUid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var transformSystem = entManager.System<SharedTransformSystem>();
        var start = Vector2.Zero;
        var landing = Vector2.Zero;

        await Server.WaitAssertion(() =>
        {
            var planned = PlanDive(diveOperator, blackboard);
            Assert.That(planned, Is.Not.Null, "nothing is in the way of it");
            blackboard.SetValue(diveOperator.Key, planned!.Value);
            start = transformSystem.GetWorldPosition(diverUid);
            landing = transformSystem.ToMapCoordinates(planned.Value).Position;

            if (!standing)
                Assert.That(entManager.System<StandingStateSystem>().Down(diverUid), "it should go down");

            entManager.System<SharedPhysicsSystem>().SetLinearVelocity(diverUid, running);
            Assert.That(diveOperator.Update(blackboard, 0f), Is.EqualTo(HTNOperatorStatus.Finished));

            var velocity = entManager.GetComponent<PhysicsComponent>(diverUid).LinearVelocity;
            if (standing)
                Assert.That(entManager.HasComponent<ThrownItemComponent>(diverUid), "it should be diving");
            else
                Assert.That(velocity, Is.EqualTo(running), "with no dive it should go on as it was");
        });

        if (!standing)
            return;

        for (var tick = 0; tick < 60; tick++)
        {
            await Pair.RunTicksSync(1);

            var flying = true;
            await Server.WaitAssertion(() =>
            {
                flying = entManager.HasComponent<ThrownItemComponent>(diverUid);
                var position = transformSystem.GetWorldPosition(diverUid);
                Assert.That(position.Y, Is.EqualTo(start.Y).Within(tolerance), $"it went off the way it checked, to {position}");

                if (!flying)
                    Assert.That(position.X, Is.EqualTo(landing.X).Within(landingTolerance), "it should land where it checked");
            });

            if (!flying)
                return;
        }

        Assert.Fail("it never landed");
    }

    /// <summary>
    ///     Fire from <paramref name="fromX"/> on, past anywhere a dive east from 0,0 could land.
    /// </summary>
    private static void SpawnFireAhead(IEntityManager entManager, EntityUid gridUid, int fromX)
    {
        for (var x = fromX; x <= 6; x++)
        {
            for (var y = -5; y <= 5; y++)
            {
                SpawnAt(entManager, Fire, gridUid, x, y);
            }
        }
    }

    /// <summary>
    ///     The tiles about where a dive straight east from the middle of 0,0 lands.
    /// </summary>
    private static List<Vector2i> GetStraightLandingTiles(DiveOperator diveOperator)
    {
        var landingX = 0.5f + diveOperator.MaxDistance;
        return [new Vector2i((int)MathF.Floor(landingX - 0.1f), 0), new Vector2i((int)MathF.Floor(landingX + 0.1f), 0)];
    }

    private static EntityCoordinates? PlanDive(DiveOperator diveOperator, NPCBlackboard blackboard)
    {
#pragma warning disable RA0004 // completes synchronously
        var (valid, effects) = diveOperator.Plan(blackboard, default).Result;
#pragma warning restore RA0004
        return valid ? (EntityCoordinates)effects![diveOperator.Key] : null;
    }

    /// <summary>
    ///     Dangers are only swept for so often.
    /// </summary>
    private async Task WaitForFire(IEntityManager entManager, EntityUid gridUid, Vector2i tile)
    {
        var coordinates = new EntityCoordinates(gridUid, tile + new Vector2(0.5f, 0.5f));

        for (var tick = 0; tick < 300; tick++)
        {
            var burning = false;
            await Server.WaitPost(() =>
                burning = (entManager.System<PathfindingSystem>().GetDangersAt(coordinates, sweep: true).Posed & NpcTileDangerKind.Fire) != 0);

            if (burning)
                return;

            await Pair.RunTicksSync(1);
        }

        Assert.Fail($"the fire at {tile} never became a danger");
    }

    private async Task<NPCBlackboard> SpawnDiver(IEntityManager entManager, EntityUid gridUid, DiveOperator diveOperator)
    {
        var blackboard = new NPCBlackboard();

        await Server.WaitPost(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(diveOperator, oneOff: true);
            blackboard.SetValue(NPCBlackboard.Owner, SpawnAt(entManager, Diver, gridUid, 0, 0));
            blackboard.SetValue(diveOperator.DestinationKey, new EntityCoordinates(gridUid, new Vector2(10.5f, 0.5f)));
        });

        await Pair.RunTicksSync(5);
        return blackboard;
    }

    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUpGrid()
    {
        var entManager = Server.EntMan;
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await Server.WaitPost(() => gridUid = MakeGrid(entManager,
            Server.ResolveDependency<ITileDefinitionManager>(),
            map.MapId,
            map.Grid,
            new Vector2i(-5, -5),
            new Vector2i(12, 5)).Owner);

        return (entManager, gridUid);
    }
}
