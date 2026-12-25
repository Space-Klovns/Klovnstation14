#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Squad;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Shared._KS14.CCVar;
using Content.Shared.Examine;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Room detection and threshold cover. The test room is 7x6 tiles of floor (x 0..6, y 0..5) walled in
///         on a 21x21 grid, with an airlock in the north wall, a window in the east wall, and a west opening
///         that is either an airlock or a bare archway. The squad of two stands inside it.
/// </summary>
public sealed class KsNpcSquadCoverTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const int RoomTileCount = 7 * 6;

    private static readonly Vector2i NorthDoor = new(3, 6);
    private static readonly Vector2i WestOpening = new(-1, 2);
    private static readonly Vector2i WindowTile = new(7, 2);

    /// <summary>
    ///     Enough for the pathfinding graph to build and the squad to form.
    /// </summary>
    private const int SettleTicks = 150;

    [Test]
    public async Task TestRoomWithDoorsIsCoveredFromGoodPositions()
    {
        var (entManager, squadMembers) = await SetUpRoom(RoomKind.TwoDoors);
        var coverSystem = entManager.System<NpcSquadCoverSystem>();
        var squadSystem = entManager.System<NpcSquadSystem>();
        var examineSystem = entManager.System<ExamineSystemShared>();
        var transformSystem = entManager.System<SharedTransformSystem>();

        await Pair.Server.WaitAssertion(() =>
        {
            var assignments = new List<NpcSquadCoverAssignment>();
            foreach (var memberUid in squadMembers)
            {
                Assert.That(coverSystem.TryGetAssignment(memberUid, out var assignment), "every member should get a threshold");
                assignments.Add(assignment);
            }

            Assert.That(squadSystem.TryGetSquad(squadMembers[0], out var squad));
            var plan = squad!.Value.Comp.CoverPlan!;

            Assert.Multiple(() =>
            {
                Assert.That(plan.HasRoom);
                Assert.That(plan.RoomTiles, Has.Count.EqualTo(RoomTileCount), "the room is exactly its floor");
                Assert.That(plan.Thresholds, Has.Count.EqualTo(2), "one threshold per door");
                Assert.That(assignments.Select(assignment => assignment.ThresholdIndex).Distinct().Count(), Is.EqualTo(2),
                    "each member should cover a different threshold");
            });

            // With fire lanes on (the default), no member's line to its threshold runs through another member,
            //      and no member stands in another's line.
            foreach (var assignment in assignments)
            {
                foreach (var other in assignments)
                {
                    if (other.Equals(assignment))
                        continue;

                    var lane = new NpcFireLane(assignment.Coordinates.Position, plan.Thresholds[assignment.ThresholdIndex].AimPoint);
                    Assert.That(NpcSquadFireLaneSystem.IsInLane(lane, other.Coordinates.Position), Is.False,
                        $"{other.Coordinates.Position} stands in the line of fire from {assignment.Coordinates.Position}");
                }
            }

            foreach (var assignment in assignments)
            {
                var threshold = plan.Thresholds[assignment.ThresholdIndex];
                var position = assignment.Coordinates.Position;
                var fromThreshold = Vector2.Normalize(position - threshold.Center);
                var offAxisDegrees = MathF.Acos(Vector2.Dot(fromThreshold, threshold.InwardNormal)) * 180f / MathF.PI;

                Assert.Multiple(() =>
                {
                    Assert.That(examineSystem.InRangeUnOccluded(
                            transformSystem.ToMapCoordinates(assignment.Coordinates),
                            transformSystem.ToMapCoordinates(new EntityCoordinates(plan.GridUid, threshold.AimPoint)),
                            20f,
                            null),
                        $"cover position {position} cannot see its threshold");

                    Assert.That(offAxisDegrees, Is.GreaterThanOrEqualTo(15f),
                        $"cover position {position} stands in the fatal funnel of the threshold at {threshold.Center}");

                    Assert.That(Vector2.Distance(position, WindowTile + new Vector2(0.5f, 0.5f)), Is.GreaterThan(1.5f),
                        $"cover position {position} is right next to the window");
                });
            }
        });
    }

    /// <summary>
    ///     A member busy with a plan of its own is assigned cover like the rest, but keeps its claim on the spot that plan is
    ///         for.
    /// </summary>
    [Test]
    public async Task TestCoverPlanLeavesAMembersOwnClaimAlone()
    {
        var (entManager, squadMembers) = await SetUpRoom(RoomKind.TwoDoors);
        var coverSystem = entManager.System<NpcSquadCoverSystem>();
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();
        var (busyUid, idleUid) = (squadMembers[0], squadMembers[1]);

        await Pair.Server.WaitAssertion(() =>
        {
            var ownCoordinates = entManager.GetComponent<TransformComponent>(busyUid).Coordinates;
            claimSystem.Claim(busyUid, ownCoordinates, System.TimeSpan.FromMinutes(5), clearanceRadius: 1f, source: this);

            Assert.That(coverSystem.TryGetAssignment(busyUid, out _), "the busy member should be assigned cover too");
            Assert.That(coverSystem.TryGetAssignment(idleUid, out var idleAssignment), "the idle member should be assigned cover");

            Assert.That(claimSystem.TryGetClaim(busyUid, out var busyClaim), "the busy member's claim is gone");
            Assert.That(busyClaim, Is.EqualTo(ownCoordinates), "the busy member's claim was replaced");
            Assert.That(claimSystem.TryGetClaim(idleUid, out var idleClaim), "the idle member should have claimed its cover");
            Assert.That(idleClaim, Is.EqualTo(idleAssignment.Coordinates));
        });
    }

    /// <summary>
    ///     A member that was busy when it was assigned its cover claims it once it sets off there, so that no one else takes it.
    /// </summary>
    [Test]
    public async Task TestMemberClaimsItsCoverWhenItGoesThere()
    {
        var (entManager, squadMembers) = await SetUpRoom(RoomKind.TwoDoors);
        var coverSystem = entManager.System<NpcSquadCoverSystem>();
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();
        var busyUid = squadMembers[0];

        await Pair.Server.WaitAssertion(() =>
        {
            var ownCoordinates = entManager.GetComponent<TransformComponent>(busyUid).Coordinates;
            claimSystem.Claim(busyUid, ownCoordinates, System.TimeSpan.FromMinutes(5), clearanceRadius: 1f, source: this);
            Assert.That(coverSystem.TryGetAssignment(busyUid, out var assignment), "the busy member should be assigned cover");

            var squadCoverOperator = new SquadCoverOperator();
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(squadCoverOperator, oneOff: true);
            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, busyUid);
            squadCoverOperator.Update(blackboard, 0f);

            Assert.That(claimSystem.TryGetClaim(busyUid, out var claimCoordinates), "it has claimed nothing");
            Assert.That(claimCoordinates, Is.EqualTo(assignment.Coordinates), "it should have claimed its cover");
        });
    }

    /// <summary>
    ///     What hostiles have claimed does not count against a spot for the squad, though what others have does.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestHostileClaimsDoNotMarkCoverDown(bool hostile)
    {
        var (entManager, squadMembers) = await SetUpRoom(RoomKind.TwoDoors);
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();

        await Pair.Server.WaitAssertion(() =>
        {
            var gridUid = entManager.GetComponent<TransformComponent>(squadMembers[0]).GridUid!.Value;
            var claimantUid = SpawnAt(entManager, hostile ? NanoTrasenMob : SyndicateMob, gridUid, 2, 2);
            var coordinates = entManager.GetComponent<TransformComponent>(claimantUid).Coordinates;
            claimSystem.Claim(claimantUid, coordinates, System.TimeSpan.FromMinutes(5), clearanceRadius: 1f);

            var penalty = claimSystem.GetClaimPenalty(coordinates, clearanceRadius: 1f, allyUid: squadMembers[0]);
            Assert.That(penalty, Is.EqualTo(hostile ? 1f : 0f));
        });
    }

    /// <summary>
    ///     With all of them busy, none claims the cover it is assigned, but it still counts as taken: no two get the same.
    /// </summary>
    [Test]
    public async Task TestBusyMembersAreNotAssignedTheSameCover()
    {
        await OverrideCVar(Side.Server, KsCCVars.NpcSquadFireLanes, false); // which would keep them apart too

        var (entManager, squadMembers) = await SetUpRoom(RoomKind.TwoDoors);
        var coverSystem = entManager.System<NpcSquadCoverSystem>();
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();

        // More members than doors, so some have to cover the same one.
        await Pair.Server.WaitPost(() =>
        {
            var gridUid = entManager.GetComponent<TransformComponent>(squadMembers[0]).GridUid!.Value;
            squadMembers.Add(SpawnAt(entManager, SyndicateMob, gridUid, 2, 2));
            squadMembers.Add(SpawnAt(entManager, SyndicateMob, gridUid, 2, 3));
        });

        await Pair.RunTicksSync(SettleTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            foreach (var memberUid in squadMembers)
            {
                claimSystem.Claim(memberUid,
                    entManager.GetComponent<TransformComponent>(memberUid).Coordinates.WithPosition(new Vector2(-8.5f, -8.5f)),
                    System.TimeSpan.FromMinutes(5),
                    clearanceRadius: 1f,
                    source: this);
            }

            var positions = new List<Vector2>();
            foreach (var memberUid in squadMembers)
            {
                Assert.That(coverSystem.TryGetAssignment(memberUid, out var assignment), "every member should be assigned cover");
                positions.Add(assignment.Coordinates.Position);
            }

            Assert.That(positions, Is.Unique, "each should have a spot of its own");
        });
    }

    /// <summary>
    ///     With the west airlock replaced by a bare archway, the doors-only flood leaks out into the whole grid;
    ///         the archway must then be found as a threshold of its own.
    /// </summary>
    [Test]
    public async Task TestArchwayIsDetectedAsThreshold()
    {
        var (entManager, squadMembers) = await SetUpRoom(RoomKind.DoorAndArchway);
        var coverSystem = entManager.System<NpcSquadCoverSystem>();
        var squadSystem = entManager.System<NpcSquadSystem>();

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(coverSystem.TryGetAssignment(squadMembers[0], out _));
            Assert.That(squadSystem.TryGetSquad(squadMembers[0], out var squad));

            var plan = squad!.Value.Comp.CoverPlan!;

            Assert.Multiple(() =>
            {
                Assert.That(plan.RoomTiles, Has.Count.EqualTo(RoomTileCount));
                Assert.That(plan.Thresholds, Has.Count.EqualTo(2));
                Assert.That(plan.Thresholds.Any(threshold => threshold.Tiles.Contains(WestOpening)),
                    "the archway should be a threshold");
            });
        });
    }

    /// <summary>
    ///     In open space there is no room, and no assignment, so the HTN falls back to tactical positions.
    /// </summary>
    [Test]
    public async Task TestOpenAreaHasNoRoom()
    {
        var (entManager, squadMembers) = await SetUpRoom(RoomKind.None);
        var coverSystem = entManager.System<NpcSquadCoverSystem>();
        var squadSystem = entManager.System<NpcSquadSystem>();

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(coverSystem.TryGetAssignment(squadMembers[0], out _), Is.False);
            Assert.That(squadSystem.TryGetSquad(squadMembers[0], out var squad));
            Assert.That(squad!.Value.Comp.CoverPlan!.HasRoom, Is.False);
        });
    }

    /// <summary>
    ///     One door on the west wall and a window directly behind the tile that scores best on distance, angle
    ///         and wall cover alone - so only the window penalty keeps the member off it.
    /// </summary>
    [Test]
    public async Task TestCoverAvoidsWindow()
    {
        var windowTile = new Vector2i(1, -1);
        var assignment = await GetSoloAssignment(windowTile, pillar: false);

        Assert.That(Vector2.Distance(assignment.Coordinates.Position, windowTile + new Vector2(0.5f, 0.5f)), Is.GreaterThan(1.5f),
            $"cover position {assignment.Coordinates.Position} is right next to the window");
    }

    /// <summary>
    ///     One door on the west wall and a pillar that gives the tile straight in front of the door, at the ideal
    ///         standoff, a wall at its back - so only the funnel penalty keeps the member off the door's axis.
    /// </summary>
    [Test]
    public async Task TestCoverAvoidsFatalFunnel()
    {
        var assignment = await GetSoloAssignment(windowTile: null, pillar: true);
        var doorCenter = new Vector2(-0.5f, 2.5f);
        var fromDoor = Vector2.Normalize(assignment.Coordinates.Position - doorCenter);
        var offAxisDegrees = MathF.Acos(Vector2.Dot(fromDoor, new Vector2(1f, 0f))) * 180f / MathF.PI;

        Assert.That(offAxisDegrees, Is.GreaterThanOrEqualTo(15f),
            $"cover position {assignment.Coordinates.Position} stands in the door's fatal funnel");
    }

    /// <summary>
    ///     <c>wallPreference: 1</c> puts the NPC against a wall, and <c>-1</c> out in the open, in the same room.
    ///         Each is checked against the other, so a knob that did nothing fails one of the two.
    /// </summary>
    [Test]
    public async Task TestWallPreferenceIsHonoured()
    {
        var wallHugger = await GetSoloAssignment(windowTile: null, pillar: false, WallHuggerMob);
        var openFloor = await GetSoloAssignment(windowTile: null, pillar: false, OpenFloorMob);

        Assert.Multiple(() =>
        {
            Assert.That(CountRoomWalls(wallHugger), Is.GreaterThanOrEqualTo(3),
                $"a wall-preferring NPC picked {wallHugger.Coordinates.Position}, out in the open");
            Assert.That(CountRoomWalls(openFloor), Is.EqualTo(0),
                $"an open-preferring NPC picked {openFloor.Coordinates.Position}, against a wall");
        });
    }

    /// <summary>
    ///     A squad that avoids kill zones does not take up cover where one of its own has just gone down: in two
    ///         identical rooms, the spot picked in the first is a kill zone in the second, and is passed over there.
    /// </summary>
    [Test]
    public async Task TestCoverAvoidsKillZone()
    {
        var first = await GetSoloAssignment(windowTile: null, pillar: false, ZoneShyMob);
        var second = await GetSoloAssignment(windowTile: null, pillar: false, ZoneShyMob, (entManager, gridUid) =>
        {
            entManager.System<Content.Server._KS14.NPC.KillZones.NpcKillZoneSystem>().AddZone(
                gridUid,
                new EntityCoordinates(gridUid, first.Coordinates.Position),
                reach: 2,
                System.TimeSpan.FromMinutes(1),
                new HashSet<Robust.Shared.Prototypes.ProtoId<Content.Shared.NPC.Prototypes.NpcFactionPrototype>> { "Syndicate" });
        });

        Assert.That(Vector2.Distance(first.Coordinates.Position, second.Coordinates.Position), Is.GreaterThan(1f),
            $"cover at {second.Coordinates.Position} is in the kill zone around {first.Coordinates.Position}");
    }

    private const string ZoneShyMob = "KsSquadCoverTestMobZoneShy";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsSquadCoverTestMobZoneShy
  components:
  - type: NpcSquadMember
    cover:
      killZoneAvoidance: 1
";

    /// <summary>
    ///     How many of the eight tiles around a cover position are outside the 7x6 test room.
    /// </summary>
    private static int CountRoomWalls(NpcSquadCoverAssignment assignment)
    {
        var tile = new Vector2i((int)MathF.Floor(assignment.Coordinates.Position.X), (int)MathF.Floor(assignment.Coordinates.Position.Y));
        var count = 0;

        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                if (x == 0 && y == 0)
                    continue;

                var neighbour = tile + new Vector2i(x, y);
                if (neighbour.X is < 0 or > 6 || neighbour.Y is < 0 or > 5)
                    count++;
            }
        }

        return count;
    }

    /// <summary>
    ///     A lone NPC in the 7x6 room with only the west airlock, an optional window in the wall, and an optional
    ///         pillar at x 3, y 1..3.
    /// </summary>
    /// <param name="beforePlan">Run once the room has settled, just before the cover plan is worked out.</param>
    private async Task<NpcSquadCoverAssignment> GetSoloAssignment(Vector2i? windowTile,
        bool pillar,
        string mobPrototype = SyndicateMob,
        System.Action<IEntityManager, EntityUid>? beforePlan = null)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var coverSystem = entManager.System<NpcSquadCoverSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid memberUid = default;
        EntityUid gridUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-10, -10), new Vector2i(10, 10)).Owner;

            for (var x = -1; x <= 7; x++)
            {
                for (var y = -1; y <= 6; y++)
                {
                    var tile = new Vector2i(x, y);
                    var isWall = x is -1 or 7 || y is -1 or 6;
                    var isPillar = pillar && x == 3 && y is >= 1 and <= 3;

                    if (!isWall && !isPillar)
                        continue;

                    var prototype = tile == WestOpening ? "Airlock"
                        : tile == windowTile ? "Window"
                        : "WallSolid";

                    SpawnAt(entManager, prototype, gridUid, x, y);
                }
            }

            memberUid = SpawnAt(entManager, mobPrototype, gridUid, 5, 4);
        });

        await Pair.RunTicksSync(SettleTicks);

        NpcSquadCoverAssignment assignment = default;
        await server.WaitAssertion(() =>
        {
            beforePlan?.Invoke(entManager, gridUid);
            Assert.That(coverSystem.TryGetAssignment(memberUid, out assignment), "the lone NPC should get the door");
        });

        return assignment;
    }

    /// <summary>
    ///     A threat in the next room over moves the squad: the plan covers the room the threat is in, and every
    ///         cover position is in it, not in the room the squad is standing in.
    /// </summary>
    [Test]
    public async Task TestSquadGoesToThreatRoom()
    {
        var plan = await PlanWithThreatInTwoRooms(new Vector2(11.5f, 2.5f));

        Assert.Multiple(() =>
        {
            Assert.That(plan.SeededFromThreat, "the plan should be for the threat's room");
            Assert.That(plan.RoomTiles, Does.Contain(new Vector2i(11, 2)), "the threat's room should be covered");
            Assert.That(plan.RoomTiles, Does.Not.Contain(new Vector2i(3, 2)), "the squad's own room should not be");
            Assert.That(plan.Assignments.Values.All(assignment => assignment.Coordinates.Position.X > 8f),
                "every cover position should be in the threat's room");
        });
    }

    /// <summary>
    ///     A threat last seen in the doorway between the rooms means the room beyond it, not the squad's own.
    /// </summary>
    [Test]
    public async Task TestThreatInDoorwayMeansRoomBeyond()
    {
        var plan = await PlanWithThreatInTwoRooms(new Vector2(7.5f, 2.5f));

        Assert.That(plan.RoomTiles, Does.Contain(new Vector2i(11, 2)), "a threat in the doorway should send the squad through it");
    }

    /// <summary>
    ///     Two 7x6 rooms side by side, joined by an airlock at (7, 2), with a second airlock out of the west room.
    ///         The squad of two stands in the west room; the threat is reported at <paramref name="threatPosition"/>.
    /// </summary>
    private async Task<NpcSquadCoverPlan> PlanWithThreatInTwoRooms(Vector2 threatPosition)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var coverSystem = entManager.System<NpcSquadCoverSystem>();
        var squadSystem = entManager.System<NpcSquadSystem>();
        var map = await Pair.CreateTestMap();

        EntityUid gridUid = default;
        var squadMembers = new List<EntityUid>();

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-10, -10), new Vector2i(20, 10)).Owner;

            for (var x = -1; x <= 15; x++)
            {
                for (var y = -1; y <= 6; y++)
                {
                    var isWall = x is -1 or 7 or 15 || y is -1 or 6;
                    if (!isWall)
                        continue;

                    var tile = new Vector2i(x, y);
                    SpawnAt(entManager, tile == WestOpening || tile == new Vector2i(7, 2) ? "Airlock" : "WallSolid", gridUid, x, y);
                }
            }

            squadMembers.Add(SpawnAt(entManager, SyndicateMob, gridUid, 3, 2));
            squadMembers.Add(SpawnAt(entManager, SyndicateMob, gridUid, 4, 3));
        });

        await Pair.RunTicksSync(SettleTicks);

        NpcSquadCoverPlan plan = default!;
        await server.WaitAssertion(() =>
        {
            squadSystem.ReportThreat(squadMembers[0], new EntityCoordinates(gridUid, threatPosition));

            Assert.That(coverSystem.TryGetAssignment(squadMembers[0], out _), "the squad should find a room to cover");
            Assert.That(squadSystem.TryGetSquad(squadMembers[0], out var squad));
            plan = squad!.Value.Comp.CoverPlan!;
        });

        return plan;
    }

    private enum RoomKind
    {
        None,
        TwoDoors,
        DoorAndArchway,
    }

    private async Task<(IEntityManager EntManager, List<EntityUid> SquadMembers)> SetUpRoom(RoomKind roomKind)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        var squadMembers = new List<EntityUid>();

        await server.WaitPost(() =>
        {
            var gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-10, -10), new Vector2i(10, 10)).Owner;

            if (roomKind != RoomKind.None)
            {
                for (var x = -1; x <= 7; x++)
                {
                    for (var y = -1; y <= 6; y++)
                    {
                        if (x is > -1 and < 7 && y is > -1 and < 6)
                            continue;

                        var tile = new Vector2i(x, y);
                        var prototype = tile == NorthDoor ? "Airlock"
                            : tile == WindowTile ? "Window"
                            : tile == WestOpening ? (roomKind == RoomKind.TwoDoors ? "Airlock" : null)
                            : "WallSolid";

                        if (prototype != null)
                            SpawnAt(entManager, prototype, gridUid, x, y);
                    }
                }
            }

            squadMembers.Add(SpawnAt(entManager, SyndicateMob, gridUid, 3, 2));
            squadMembers.Add(SpawnAt(entManager, SyndicateMob, gridUid, 4, 3));
        });

        await Pair.RunTicksSync(SettleTicks);

        return (entManager, squadMembers);
    }
}
