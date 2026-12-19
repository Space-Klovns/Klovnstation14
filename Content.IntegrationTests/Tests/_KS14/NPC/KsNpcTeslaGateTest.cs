#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Dangers;
using Content.Server._KS14.TeslaGate;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     An armed tesla gate is a wall to every NPC but its garrison, simple or not, whether the gate is momentarily standing
///         down or not; and a danger on another grid changes nothing for an NPC walking straight at its target.
/// </summary>
[TestFixture]
[TestOf(typeof(PathfindingSystem))]
public sealed class KsNpcTeslaGateTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _gate = "KsNpcGateTestGate";
    private readonly EntProtoId _outsider = "KsNpcGateTestOutsider";
    private readonly EntProtoId _avoider = "KsNpcGateTestAvoider";
    private readonly EntProtoId _garrison = "KsNpcGateTestGarrison";
    private readonly EntProtoId _fire = "KsNpcGateTestFire";

    /// <summary>
    ///     Long enough for a new navmesh chunk, and for the gate to have armed.
    /// </summary>
    private const int NavmeshTicks = 90;

    /// <summary>
    ///     The gate is in the wall at x = 2, on this row.
    /// </summary>
    private const int GateY = 0;

    /// <summary>
    ///     Where the second way through the wall is, when there is one.
    /// </summary>
    private const int SecondDoorwayY = -4;

    [TestPrototypes]
    private const string Prototypes = @"
- type: npcFaction
  id: KsNpcGateTestGarrisonFaction

- type: entity
  id: KsNpcGateTestGate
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
          bounds: '-0.3, -0.3, 0.3, 0.3'
        hard: false
        mask:
        - MobMask
        layer:
        - AirlockLayer
  - type: Appearance
  - type: PointLight
    enabled: false
  - type: ApcPowerReceiver
    needsPower: false
  - type: TeslaGate
    enabled: true
    pulseInterval: 1
    shockLength: 0.5
  - type: TeslaGateGarrison
    factions:
    - KsNpcGateTestGarrisonFaction
    detectionRadius: 2.5
    holdTime: 1
    telegraphTime: 1
    checkInterval: 0.1

# No NpcAvoidsTileDanger: a simple NPC, as a SimpleHumanoidHostileCompound mob is.
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsNpcGateTestOutsider
  components:
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier

# One that minds fire too, as operatives do.
- type: entity
  parent: KsNpcGateTestOutsider
  id: KsNpcGateTestAvoider
  components:
  - type: NpcAvoidsTileDanger
    dangers: Fire

- type: entity
  parent: KsNpcGateTestAvoider
  id: KsNpcGateTestGarrison
  components:
  - type: NpcFactionMember
    factions:
    - KsNpcGateTestGarrisonFaction

- type: entity
  id: KsNpcGateTestFire
  components:
  - type: NpcTileDanger
    dangers: Fire
";

    /// <summary>
    ///     With an armed gate in the only way through, no NPC outside its garrison gets a path: not one that minds dangers,
    ///         not a simple one, and not while the gate stands down for a garrison mob beside it.
    /// </summary>
    [TestCase("KsNpcGateTestOutsider", false)]
    [TestCase("KsNpcGateTestAvoider", false)]
    [TestCase("KsNpcGateTestOutsider", true)]
    public async Task TestGateInTheOnlyDoorwayIsNoWay(string mob, bool garrisonBeside)
    {
        var (entManager, gridUid) = await SetUpWall(secondDoorway: false);
        EntityUid npcUid = default;
        EntityUid gateUid = default;

        await Pair.Server.WaitPost(() =>
        {
            npcUid = SpawnAt(entManager, mob, gridUid, 0, 0);
            gateUid = SpawnAt(entManager, _gate, gridUid, 2, GateY);

            if (garrisonBeside)
                SpawnAt(entManager, _garrison, gridUid, 3, GateY + 1);
        });

        await Settle(entManager);

        if (garrisonBeside)
        {
            await Pair.Server.WaitAssertion(() =>
            {
                var teslaGateSystem = entManager.System<TeslaGateSystem>();
                var gate = (gateUid, entManager.GetComponent<Content.Shared._KS14.TeslaGate.TeslaGateComponent>(gateUid));
                Assert.That(teslaGateSystem.IsArmed(gate), Is.False, "the gate should be standing down for its garrison");
                Assert.That(teslaGateSystem.IsArmed(gate, ignoreStandby: true), "the gate should be armed but for its garrison");
            });
        }

        var path = await FindPath(entManager, npcUid, TileCentre(gridUid, 4, GateY));

        Assert.That(path.Result, Is.EqualTo(PathResult.NoPath),
            $"a path through the gate was found: {string.Join(", ", path.Path.Select(poly => poly.Box.Center))}");
    }

    /// <summary>
    ///     With another way through, it takes that one, however much further it is.
    /// </summary>
    [TestCase("KsNpcGateTestOutsider")]
    [TestCase("KsNpcGateTestAvoider")]
    public async Task TestSecondDoorwayIsTaken(string mob)
    {
        var (entManager, gridUid) = await SetUpWall(secondDoorway: true);
        EntityUid npcUid = default;

        await Pair.Server.WaitPost(() =>
        {
            npcUid = SpawnAt(entManager, mob, gridUid, 0, 0);
            SpawnAt(entManager, _gate, gridUid, 2, GateY);
        });

        await Settle(entManager);

        var path = await FindPath(entManager, npcUid, TileCentre(gridUid, 4, GateY));

        Assert.That(path.Result, Is.EqualTo(PathResult.Path), "the second doorway should be a way through");
        Assert.That(path.Path.Any(poly => IsOnTile(poly, 2, GateY)), Is.False, "it should not go through the gate");
        Assert.That(path.Path.Any(poly => IsOnTile(poly, 2, SecondDoorwayY)), "it should go through the second doorway");
    }

    /// <summary>
    ///     The garrison paths through its own gate, armed or not: it stands down as they come.
    /// </summary>
    [Test]
    public async Task TestGarrisonPathsThroughItsGate()
    {
        var (entManager, gridUid) = await SetUpWall(secondDoorway: true);
        EntityUid npcUid = default;

        await Pair.Server.WaitPost(() =>
        {
            // Out of the gate's sight, so it is live when the path is found.
            npcUid = SpawnAt(entManager, _garrison, gridUid, -4, GateY);
            SpawnAt(entManager, _gate, gridUid, 2, GateY);
        });

        await Settle(entManager);

        await Pair.Server.WaitAssertion(() => Assert.That(entManager.System<PathfindingSystem>()
            .IsDangerous(gridUid, new Vector2i(2, GateY), NpcTileDangerKind.Shock), "the gate should be armed"));

        var path = await FindPath(entManager, npcUid, TileCentre(gridUid, 4, GateY));

        Assert.That(path.Result, Is.EqualTo(PathResult.Path));
        Assert.That(path.Path.Any(poly => IsOnTile(poly, 2, GateY)), "the garrison should go through its own gate");
    }

    /// <summary>
    ///     Live: an NPC outside the garrison, simple or not, sent to the far side of the gate never steps onto it. Neither
    ///         from a few tiles off, where it asks for a path and finds none, nor from right beside it, where it would walk
    ///         straight there without asking for a path at all.
    /// </summary>
    [TestCase("KsNpcGateTestOutsider", 0.5f, 4.5f)]
    [TestCase("KsNpcGateTestAvoider", 0.5f, 4.5f)]
    [TestCase("KsNpcGateTestOutsider", 1.6f, 3.05f)]
    public async Task TestOutsiderDoesNotSteerOntoTheGate(string mob, float startX, float goalX)
    {
        var (entManager, gridUid) = await SetUpWall(secondDoorway: false);
        EntityUid npcUid = default;

        await Pair.Server.WaitPost(() =>
        {
            npcUid = entManager.SpawnEntity(mob, new EntityCoordinates(gridUid, new Vector2(startX, GateY + 0.5f)));
            SpawnAt(entManager, _gate, gridUid, 2, GateY);
        });

        await Settle(entManager);
        await StartSteering(entManager, npcUid, new EntityCoordinates(gridUid, new Vector2(goalX, GateY + 0.5f)));

        var gateTile = new Box2(2, GateY, 3, GateY + 1);

        for (var i = 0; i < 240; i += 2)
        {
            await Pair.RunTicksSync(2);

            await Pair.Server.WaitAssertion(() =>
            {
                var position = entManager.GetComponent<TransformComponent>(npcUid).LocalPosition;
                Assert.That(gateTile.Contains(position), Is.False, $"it stepped onto the gate, at {position}");
            });
        }
    }

    /// <summary>
    ///     Live: the garrison walks through its own gate.
    /// </summary>
    [Test]
    public async Task TestGarrisonWalksThroughItsGate()
    {
        var (entManager, gridUid) = await SetUpWall(secondDoorway: false);
        EntityUid npcUid = default;

        await Pair.Server.WaitPost(() =>
        {
            npcUid = SpawnAt(entManager, _garrison, gridUid, -4, GateY);
            SpawnAt(entManager, _gate, gridUid, 2, GateY);
        });

        await Settle(entManager);
        await StartSteering(entManager, npcUid, TileCentre(gridUid, 4, GateY));

        var position = Vector2.Zero;

        for (var i = 0; i < 600 && position.X < 4f; i += 2)
        {
            await Pair.RunTicksSync(2);
            await Pair.Server.WaitPost(() => position = entManager.GetComponent<TransformComponent>(npcUid).LocalPosition);
        }

        Assert.That(position.X, Is.GreaterThanOrEqualTo(4f), $"it never got through its gate: it is at {position}");
    }

    /// <summary>
    ///     Chasing something in plain view, an NPC that minds fire walks straight at it, with no path, unless a danger it
    ///         minds is on the way: one somewhere else, on its grid or on another map, is nothing to it.
    /// </summary>
    [TestCase(FireWhere.OtherMap, false)]
    [TestCase(FireWhere.OffTheLine, false)]
    [TestCase(FireWhere.OnTheLine, true)]
    public async Task TestDangerElsewhereLeavesItWalkingStraight(FireWhere fireWhere, bool paths)
    {
        var (entManager, gridUid) = await SetUpGrid();
        var (_, otherGridUid) = await SetUpGrid();
        EntityUid npcUid = default, targetUid = default;

        await Pair.Server.WaitPost(() =>
        {
            npcUid = SpawnAt(entManager, _avoider, gridUid, -5, 0);
            targetUid = SpawnAt(entManager, SyndicateMob, gridUid, 5, 0);

            switch (fireWhere)
            {
                case FireWhere.OtherMap:
                    SpawnAt(entManager, _fire, otherGridUid, 0, 0);
                    break;
                case FireWhere.OffTheLine:
                    SpawnAt(entManager, _fire, gridUid, 0, 5);
                    break;
                case FireWhere.OnTheLine:
                    SpawnAt(entManager, _fire, gridUid, 0, 0);
                    break;
            }
        });

        await Settle(entManager);
        await StartSteering(entManager, npcUid, new EntityCoordinates(targetUid, Vector2.Zero));

        // A straight walk is a single poly, the target's, and no search; a path is a search, then the polys of the way.
        var pathed = false;
        for (var i = 0; i < 30; i++)
        {
            await Pair.RunTicksSync(1);
            await Pair.Server.WaitPost(() =>
            {
                var steeringComponent = entManager.GetComponent<NPCSteeringComponent>(npcUid);
                pathed |= steeringComponent.Pathfind || steeringComponent.CurrentPath.Count > 1;
            });
        }

        Assert.That(pathed, Is.EqualTo(paths), paths
            ? "a fire on the way should have it take a path"
            : "a fire off its way should leave it walking straight at its target");
    }

    /// <summary>
    ///     NPCs that mind nothing but what is impassable never have fires, gas fires and blasts swept for, however many of
    ///         them are on their way somewhere and whatever burns: only one that minds fire does. An armed gate among them
    ///         is still a wall, kept without a sweep, and is not rebuilt while nothing about it changes.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TestNpcsMindingOnlyGatesCauseNoSweep(bool withGate)
    {
        var (entManager, gridUid) = await SetUpWall(secondDoorway: true);
        var pathfindingSystem = entManager.System<PathfindingSystem>();
        var npcUids = new List<EntityUid>();

        await Pair.Server.WaitPost(() =>
        {
            for (var y = -2; y <= 2; y += 2)
            {
                npcUids.Add(SpawnAt(entManager, _outsider, gridUid, -4, y));
            }

            // Something burning, which none of them minds.
            SpawnAt(entManager, _fire, gridUid, 0, 4);

            if (withGate)
                SpawnAt(entManager, _gate, gridUid, 2, GateY);
        });

        await Settle(entManager);

        var sweepsBefore = 0;
        var rebuildsBefore = 0;
        await Pair.Server.WaitPost(() =>
        {
            sweepsBefore = pathfindingSystem.TileDangerSweeps;
            rebuildsBefore = pathfindingSystem.ImpassableDangerRebuilds;
        });

        for (var i = 0; i < npcUids.Count; i++)
        {
            await StartSteering(entManager, npcUids[i], TileCentre(gridUid, 4, -2 + i * 2));
        }

        var tickRate = (float) Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        await Pair.RunTicksSync((int) (4f * tickRate));

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(pathfindingSystem.TileDangerSweeps - sweepsBefore, Is.EqualTo(0),
                "NPCs that mind only impassable dangers had fires swept for");
            Assert.That(pathfindingSystem.ImpassableDangerRebuilds - rebuildsBefore, Is.EqualTo(0),
                "the impassable dangers were rebuilt with nothing about them changed");

            if (withGate)
            {
                Assert.That(pathfindingSystem.IsDangerous(gridUid, new Vector2i(2, GateY), NpcTileDangerKind.Shock),
                    "the armed gate should still be an impassable danger");
            }
        });

        // The control: one that minds fire does have them swept for, so the count is live.
        EntityUid avoiderUid = default;
        await Pair.Server.WaitPost(() => avoiderUid = SpawnAt(entManager, _avoider, gridUid, -4, -4));
        await StartSteering(entManager, avoiderUid, TileCentre(gridUid, 4, -4));
        await Pair.RunTicksSync((int) (2f * tickRate));

        await Pair.Server.WaitAssertion(() => Assert.That(pathfindingSystem.TileDangerSweeps, Is.GreaterThan(sweepsBefore),
            "an NPC that minds fire should have fires swept for"));
    }

    public enum FireWhere : byte
    {
        OtherMap,
        OffTheLine,
        OnTheLine,
    }

    private async Task Settle(IEntityManager entManager)
    {
        await Pair.RunTicksSync(NavmeshTicks);
        await Pair.Server.WaitPost(() => entManager.System<PathfindingSystem>().RefreshTileDangersNow());
    }

    private async Task StartSteering(IEntityManager entManager, EntityUid npcUid, EntityCoordinates target)
    {
        await Pair.Server.WaitPost(() =>
        {
            entManager.System<NPCSteeringSystem>().Register(npcUid, target);
            entManager.System<NPCSystem>().WakeNPC(npcUid, entManager.GetComponent<HTNComponent>(npcUid));
        });
    }

    private static EntityCoordinates TileCentre(EntityUid gridUid, int x, int y)
    {
        return new EntityCoordinates(gridUid, new Vector2(x + 0.5f, y + 0.5f));
    }

    private static bool IsOnTile(PathPoly poly, int x, int y)
    {
        var center = poly.Box.Center;
        return (int) MathF.Floor(center.X) == x && (int) MathF.Floor(center.Y) == y;
    }

    private async Task<PathResultEvent> FindPath(IEntityManager entManager, EntityUid npcUid, EntityCoordinates target)
    {
        System.Threading.Tasks.Task<PathResultEvent> pathTask = default!;
        await Pair.Server.WaitPost(() => pathTask = entManager.System<PathfindingSystem>().GetPath(npcUid,
            entManager.GetComponent<TransformComponent>(npcUid).Coordinates,
            target,
            0.5f,
            default));

        for (var i = 0; i < 120 && !pathTask.IsCompleted; i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(pathTask.IsCompletedSuccessfully, "the path request never finished");
        return await pathTask;
    }

    /// <summary>
    ///     A grid with a wall the whole way across at x = 2, open on the gate's row (for the gate) and, if asked, on another.
    /// </summary>
    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUpWall(bool secondDoorway, int size = 6)
    {
        var (entManager, gridUid) = await SetUpGrid(size);

        await Pair.Server.WaitPost(() =>
        {
            GiveGravity(entManager, gridUid);

            for (var y = -size; y <= size; y++)
            {
                if (y == GateY || secondDoorway && y == SecondDoorwayY)
                    continue;

                SpawnAt(entManager, TestWall, gridUid, 2, y);
            }
        });

        return (entManager, gridUid);
    }

    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUpGrid(int size = 6)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-size, -size), new Vector2i(size, size)).Owner;
        });

        return (entManager, gridUid);
    }
}
