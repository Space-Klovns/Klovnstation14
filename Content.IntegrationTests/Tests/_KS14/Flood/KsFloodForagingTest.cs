using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Flood.Npc.Abilities;
using Content.Server._KS14.Flood.Npc.Coordination;
using Content.Server.Gravity;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Gravity;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// That the hive doesn't pile up in one place: producers stop where there are enough infectors, and the forms that are
/// too many go elsewhere.
/// </summary>
[TestOf(typeof(KsFloodCoordinationSystem))]
public sealed class KsFloodForagingTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const int CrowdLimit = 3;
    private const int GroupSize = 2;
    private const int CrowdRadius = 5;
    private const int MinDistance = 12;
    private const int ProducerLimit = 2;
    private const int MaxDistance = 20;
    private const int Size = 51;
    private const int Middle = Size / 2;

    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  parent: {KsFloodAiTest.InfectorId}
  id: KsTestFloodForager
  components:
  - type: KsFloodSwarm
    mergeInterval: 10000
  - type: KsFloodAssignment
    radius: 8
    foraging:
      crowdLimit: {CrowdLimit}
      groupSize: {GroupSize}
      crowdRadius: {CrowdRadius}
      minDistance: {MinDistance}
      maxDistance: {MaxDistance}
      arrivalRange: 3
      timeout: 60
      rest: 5

- type: entity
  parent: BaseAction
  id: KsTestFloodActionBud
  components:
  - type: Action
    useDelay: 1
  - type: InstantAction
    event: !type:KsFloodSpawnActionEvent
      prototype: {KsFloodAiTest.InfectorId}

- type: entity
  parent: KsFloodConstructor
  id: KsTestFloodProducer
  components:
  - type: ActionGrant
    actions:
    - KsTestFloodActionBud
  - type: KsFloodAbilityUser
    useInterval: 1
    infectorRange: 40
    nearbyInfectorLimit: {ProducerLimit}
";

    private readonly EntProtoId _forager = "KsTestFloodForager";
    private readonly EntProtoId _producer = "KsTestFloodProducer";
    private readonly EntProtoId _human = KsFloodAiTest.HumanId;
    private static readonly EntProtoId Wall = "WallSolid";

    [Test]
    public async Task OnlyTheSurplusLeavesAndInSmallGroups()
    {
        var map = await CreateRoom();
        await Server.WaitAssertion(() =>
        {
            var foragers = SpawnForagers(map, CrowdLimit + 2 * GroupSize);

            // One search a pass.
            Coordinate(1);
            Assert.That(foragers.Count(uid => Destination(uid) != null), Is.EqualTo(GroupSize), "One group should leave at a time.");
            Coordinate(4);
            var leavers = foragers.Where(uid => Destination(uid) != null).ToList();
            Assert.That(leavers, Has.Count.EqualTo(2 * GroupSize), "Everyone over the limit should leave, and nobody else.");

            var groups = leavers.GroupBy(uid => Destination(uid)!.Value.Position).ToList();
            Assert.That(groups.Select(group => group.Count()), Is.All.EqualTo(GroupSize), "They should leave in groups.");
            Assert.That(Vector2.Distance(groups[0].Key, groups[1].Key), Is.GreaterThan(CrowdRadius), "Two groups should not form one crowd.");
            foreach (var group in groups)
            {
                Assert.That(Vector2.Distance(group.Key, SComp<TransformComponent>(foragers[0]).LocalPosition), Is.GreaterThan(MinDistance - 2));
            }
        });
    }

    [Test]
    public async Task TheSurplusWalksToWhereItWasSent()
    {
        var map = await CreateRoom();
        EntityUid leaver = default;
        Vector2 destination = default;
        await Server.WaitAssertion(() =>
        {
            var foragers = SpawnForagers(map, CrowdLimit + 1);
            Coordinate(1);
            leaver = foragers.Single(uid => Destination(uid) != null);
            destination = Destination(leaver)!.Value.Position;
        });

        await RunUntil(30, () => Destination(leaver) == null);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Destination(leaver), Is.Null, "It never got there.");
            Assert.That(Vector2.Distance(SComp<TransformComponent>(leaver).LocalPosition, destination), Is.LessThan(4f),
                "It should give up its destination only by reaching it.");
        });
    }

    [Test]
    public async Task ADestinationWithNoWayToItIsDropped()
    {
        var map = await CreateRoom();
        EntityUid leaver = default;
        await Server.WaitPost(() =>
        {
            // Everything far enough away is behind it.
            const int ring = 8;
            for (var x = -ring; x <= ring; x++)
            for (var y = -ring; y <= ring; y++)
            {
                if (Math.Max(Math.Abs(x), Math.Abs(y)) == ring)
                    SSpawnAtPosition(Wall, At(map, Middle + x, Middle + y));
            }
        });
        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            var foragers = SpawnForagers(map, CrowdLimit + 1);
            Coordinate(1);
            leaver = foragers.Single(uid => Destination(uid) != null);
        });

        await RunUntil(10, () => Destination(leaver) == null);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Destination(leaver), Is.Null, "It should drop a place it can't reach well before its time is up.");
            Assert.That(SComp<KsFloodAssignmentComponent>(leaver).NextForage, Is.GreaterThan(Server.Timing.CurTime), "It should rest before trying again.");
        });
    }

    [Test]
    public async Task OrdersAndBodiesComeBeforeForaging()
    {
        var map = await CreateRoom();
        EntityUid leaver = default;
        EntityUid corpse = default;
        await Server.WaitAssertion(() =>
        {
            var foragers = SpawnForagers(map, CrowdLimit + 2);
            var ordered = foragers[^1];
            SComp<HTNComponent>(ordered).Blackboard.SetValue(NPCBlackboard.FollowTarget, At(map, Middle + 4, Middle));
            Coordinate(4);
            Assert.That(Destination(ordered), Is.Null, "One under orders should not be sent off.");
            leaver = foragers.Single(uid => Destination(uid) != null);

            // Far from those that stay, in a corner beyond every destination, with the body further into it.
            SEntMan.System<SharedTransformSystem>().SetCoordinates(leaver, At(map, 6, 6));
            corpse = SSpawnAtPosition(_human, At(map, 3, 3));
            SEntMan.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
        });

        await RunUntil(10, () => SEntMan.Deleted(leaver) || SComp<KsFloodInfectorComponent>(leaver).Host == corpse);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.Deleted(leaver) || SComp<KsFloodInfectorComponent>(leaver).Host == corpse, Is.True,
                "It should turn back for a body it passes."));
    }

    [Test]
    public async Task ProducersStopWhereThereAreEnough()
    {
        var map = await CreateRoom();
        await Server.WaitPost(() => SSpawnAtPosition(_producer, At(map, Middle, Middle)));

        var most = 0;
        await RunUntil(12, () =>
        {
            most = Math.Max(most, CountInfectors());
            return false;
        });
        await Server.WaitAssertion(() =>
            Assert.That(most, Is.EqualTo(ProducerLimit), "It should make as many as belong there, and then stop."));
    }

    private int CountInfectors()
    {
        var count = 0;
        var query = SEntMan.EntityQueryEnumerator<KsFloodInfectorComponent>();
        while (query.MoveNext(out _, out _))
            count++;

        return count;
    }

    private List<EntityUid> SpawnForagers(TestMapData map, int count)
    {
        var foragers = new List<EntityUid>();
        for (var i = 0; i < count; i++)
            foragers.Add(SSpawnAtPosition(_forager, At(map, Middle - 1 + i % 3, Middle - 1 + i / 3)));

        return foragers;
    }

    private void Coordinate(int passes)
    {
        for (var i = 0; i < passes; i++)
            SEntMan.System<KsFloodCoordinationSystem>().CoordinateHive();
    }

    private EntityCoordinates? Destination(EntityUid uid)
        => SEntMan.TryGetComponent<KsFloodAssignmentComponent>(uid, out var assignmentComponent) ? assignmentComponent.ForagePosition : null;

    private EntityCoordinates At(TestMapData map, int x, int y)
        => SEntMan.System<SharedMapSystem>().GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

    private async Task RunUntil(int seconds, Func<bool> condition)
    {
        var met = false;
        for (var tick = 0; tick < seconds * Server.Timing.TickRate && !met; tick++)
        {
            await Server.WaitRunTicks(1);
            await Server.WaitPost(() => met = condition());
        }
    }

    private async Task<TestMapData> CreateRoom()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < Size; x++)
            for (var y = 0; y < Size; y++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            var gravityComponent = SEntMan.EnsureComponent<GravityComponent>(map.Grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(map.Grid.Owner, gravityComponent);
        });
        // The navmesh takes a moment to catch up with the floor. Until then there is no way anywhere.
        await Server.WaitRunTicks(Server.Timing.TickRate * 2);
        return map;
    }
}
