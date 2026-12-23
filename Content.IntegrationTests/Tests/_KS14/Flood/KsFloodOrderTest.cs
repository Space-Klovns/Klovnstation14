using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server.Gravity;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Npc.Abilities;
using Content.Server._KS14.Flood.Npc.Coordination;
using Content.Shared.Damage.Components;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Content.Shared.Pointing;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodCoordinationSystem))]
public sealed class KsFloodOrderTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const string TestOverseer = "KsTestFloodOrderOverseer";

    // Short orders, and no forms or constructors of its own getting in the way.
    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: KsFloodOverseer
  id: {TestOverseer}
  components:
  - type: KsFloodOverseer
    orderDuration: 20
    orderTargetMemory: 3
    orderHoldDuration: 10
  - type: KsFloodAbilityUser
    useInterval: 10000
";

    private readonly EntProtoId _overseer = TestOverseer;

    private static readonly EntProtoId LiveOverseer = "KsFloodOverseer";
    private static readonly EntProtoId Combat = "KsFloodCombat";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Growth = "KsFloodGrowth";
    private static readonly EntProtoId Pistol = "WeaponPistolMk58";
    private static readonly EntProtoId Wall = "WallSolid";
    private static readonly ProtoId<NpcFactionPrototype> FloodFaction = "KsFlood";

    [Test]
    public async Task OrderedTargetOutranksANearerEnemy()
    {
        var map = await CreateRoom(12, 5);
        await Server.WaitAssertion(() =>
        {
            var overseer = SSpawnAtPosition(_overseer, At(map, 0, 4));
            var form = SSpawnAtPosition(Combat, At(map, 2, 2));
            SEntMan.System<NPCSystem>().SleepNPC(form);
            SSpawnAtPosition(Human, At(map, 3, 2));
            var ordered = SSpawnAtPosition(Human, At(map, 8, 2));
            var board = SComp<HTNComponent>(form).Blackboard;
            var utilitySystem = SEntMan.System<NPCUtilitySystem>();

            PointAt(overseer, ordered);
            Assert.That(SEntMan.HasComponent<KsFloodOrderedComponent>(form), Is.True, "The order was not taken.");

            for (var pass = 0; pass < 2; pass++)
            {
                Assert.That(utilitySystem.GetEntities(board, "NearbyGunTargets").GetHighest(), Is.EqualTo(ordered),
                    $"Guns should be for the ordered target, hive passes: {pass}.");
                Assert.That(utilitySystem.GetEntities(board, "NearbyMeleeTargets").GetHighest(), Is.EqualTo(ordered),
                    $"So should fists and grenades, hive passes: {pass}.");
                SEntMan.System<KsFloodCoordinationSystem>().CoordinateHive();
            }
        });
    }

    [Test]
    public async Task AttackOrderStopsAWalkToAWeapon()
    {
        var map = await CreateRoom(14, 10);
        EntityUid overseer = default;
        EntityUid form = default;
        EntityUid pistol = default;
        EntityUid human = default;
        await Server.WaitPost(() =>
        {
            overseer = SSpawnAtPosition(_overseer, At(map, 0, 9));
            form = SSpawnAtPosition(Combat, At(map, 0, 1));
            pistol = SSpawnAtPosition(Pistol, At(map, 6, 1));
        });

        await RunUntil(600, () => X(form) > 2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(X(form), Is.GreaterThan(2f), "The form never set off for the pistol.");
            human = SSpawnAtPosition(Human, At(map, 2, 8));
            SEntMan.EnsureComponent<GodmodeComponent>(human);
            PointAt(overseer, human);
            Assert.That(SEntMan.HasComponent<KsFloodOrderedComponent>(form), Is.True, "The order was not taken.");
        });

        var armed = false;
        var reached = false;
        await RunUntil(900, () =>
        {
            armed |= SEntMan.System<SharedHandsSystem>().IsHolding(form, pistol);
            reached |= Distance(form, SComp<TransformComponent>(human).Coordinates) < 1.5f;
            return armed || reached;
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(armed, Is.False, "A form ordered to attack should not first fetch a weapon.");
            Assert.That(reached, Is.True, "The form should have gone to its ordered target.");
        });
    }

    [Test]
    public async Task AttackOrderEndsOnceItsTargetIsLongOutOfSight()
    {
        var map = await CreateRoom(8, 6);
        var elsewhere = await Pair.CreateTestMap();
        EntityUid form = default;
        EntityUid human = default;
        await Server.WaitAssertion(() =>
        {
            var overseer = SSpawnAtPosition(_overseer, At(map, 0, 5));
            SSpawnAtPosition(Growth, At(map, 2, 3));
            form = SSpawnAtPosition(Combat, At(map, 3, 3));
            SEntMan.System<NPCSystem>().SleepNPC(form);
            human = SSpawnAtPosition(Human, At(map, 6, 3));
            PointAt(overseer, human);
        });

        // Well past the 3 seconds it remembers a target it cannot see, and short of the 20 an order lasts.
        await RunSeconds(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodOrderedComponent>(form), Is.True, "A target in sight keeps the order.");
            SEntMan.System<SharedTransformSystem>().SetCoordinates(human, elsewhere.GridCoords);
        });

        await RunSeconds(8);
        await Server.WaitAssertion(() => AssertOrderOver(form));
    }

    // A gibbed or polymorphed target is deleted while still alive.
    [Test]
    public async Task AttackOrderEndsOnceItsTargetIsDeleted()
    {
        var map = await CreateRoom(8, 6);
        EntityUid form = default;
        EntityUid human = default;
        await Server.WaitAssertion(() =>
        {
            var overseer = SSpawnAtPosition(_overseer, At(map, 0, 5));
            form = SSpawnAtPosition(Combat, At(map, 1, 3));
            SEntMan.System<NPCSystem>().SleepNPC(form);
            human = SSpawnAtPosition(Human, At(map, 6, 3));
            PointAt(overseer, human);
            Assert.That(SEntMan.HasComponent<KsFloodOrderedComponent>(form), Is.True, "The order was not taken.");
        });

        await RunSeconds(1);
        await Server.WaitPost(() => SEntMan.DeleteEntity(human));

        // Short of the 10 seconds a rallied form holds, and the 20 an order lasts.
        await RunSeconds(3);
        await Server.WaitAssertion(() => AssertOrderOver(form));
    }

    // The target slips off after the order, and the form must go to where it was rather than to where it is now. The walk
    // there outlasts the memory of an unseen target, which only starts to run out on arriving.
    [Test]
    public async Task AttackOrderOnAnUnseenTargetWalksToWhereItWasOrdered()
    {
        var map = await CreateRoom(16, 9);
        EntityUid form = default;
        EntityCoordinates ordered = default;
        EntityCoordinates fledTo = default;
        await Server.WaitAssertion(() =>
        {
            // Two walls with their gaps at opposite ends, so that the form sees neither spot from where it starts.
            for (var y = 0; y < 7; y++)
                SSpawnAtPosition(Wall, At(map, 4, y));

            for (var y = 0; y < 9; y++)
                SSpawnAtPosition(Wall, At(map, 12, y));

            var overseer = SSpawnAtPosition(_overseer, At(map, 0, 8));
            form = SSpawnAtPosition(Combat, At(map, 1, 1));
            ordered = At(map, 8, 1);
            fledTo = At(map, 14, 1);
            var human = SSpawnAtPosition(Human, ordered);
            // The room has no air, and an order ends with its target.
            SEntMan.EnsureComponent<GodmodeComponent>(human);
            PointAt(overseer, human);
            Assert.That(SEntMan.HasComponent<KsFloodOrderedComponent>(form), Is.True, "The order was not taken.");
            SEntMan.System<SharedTransformSystem>().SetCoordinates(human, fledTo);
        });

        await RunUntil(1200, () => Distance(form, ordered) < 1.5f);
        await Server.WaitAssertion(() =>
            Assert.That(Distance(form, ordered), Is.LessThan(1.5f), "The form never went to where it was ordered."));

        // Past the 3 seconds it remembers the target, and short of the 20 an order lasts.
        await RunSeconds(6);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<KsFloodOrderedComponent>(form), Is.False, "The order never ran out."));
    }

    [Test]
    public async Task RallyOrderThatCannotBeFinishedEnds()
    {
        var map = await CreateRoom(12, 6);
        EntityUid form = default;
        await Server.WaitAssertion(() =>
        {
            var overseer = SSpawnAtPosition(_overseer, At(map, 0, 5));
            SSpawnAtPosition(Growth, At(map, 2, 3));
            form = SSpawnAtPosition(Combat, At(map, 3, 3));
            SEntMan.System<NPCSystem>().SleepNPC(form);
            Rally(overseer, At(map, 10, 3));
        });

        await RunSeconds(10);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<KsFloodOrderedComponent>(form), Is.True, "The order should still stand."));

        await RunSeconds(14);
        await Server.WaitAssertion(() => AssertOrderOver(form));
    }

    [Test]
    public async Task RalliedFormStaysForAWhileAfterArriving()
    {
        var map = await CreateRoom(14, 6);
        EntityUid form = default;
        EntityCoordinates destination = default;
        await Server.WaitPost(() =>
        {
            var overseer = SSpawnAtPosition(_overseer, At(map, 0, 5));
            form = SSpawnAtPosition(Combat, At(map, 1, 1));
            destination = At(map, 11, 1);
            Rally(overseer, destination);
        });

        await RunUntil(900, () => !HasDestination(form));
        await Server.WaitAssertion(() =>
            Assert.That(Distance(form, destination), Is.LessThan(2f), "The form never arrived."));

        // Short of the 10 seconds it holds for.
        await RunSeconds(7);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodOrderedComponent>(form), Is.True, "The order ended on arrival.");
            Assert.That(Distance(form, destination), Is.LessThan(2f), "The form wandered off the rally point.");
        });

        await RunSeconds(5);
        await Server.WaitAssertion(() => AssertOrderOver(form));
    }

    [TestCase(1, true)]
    [TestCase(3, false)]
    public async Task EnemyInMeleeReachIsNotPassedOverForTheFocus(int tiles, bool picked)
    {
        var map = await CreateRoom(12, 5);
        await Server.WaitAssertion(() =>
        {
            var form = SSpawnAtPosition(Combat, At(map, 2, 2));
            SEntMan.System<NPCSystem>().SleepNPC(form);
            var near = SSpawnAtPosition(Human, At(map, 2 + tiles, 2));
            var focus = SSpawnAtPosition(Human, At(map, 9, 2));
            var board = SComp<HTNComponent>(form).Blackboard;
            board.SetValue(KsFloodCoordinationSystem.FocusKey, focus);
            var utilitySystem = SEntMan.System<NPCUtilitySystem>();

            var expected = picked ? near : focus;
            Assert.That(utilitySystem.GetEntities(board, "NearbyGunTargets").GetHighest(), Is.EqualTo(expected));
            Assert.That(utilitySystem.GetEntities(board, "NearbyMeleeTargets").GetHighest(), Is.EqualTo(expected));
        });
    }

    [Test]
    public async Task RallyOrderSurvivesAnInterruptedPlan()
    {
        var map = await CreateRoom(14, 6);
        EntityUid form = default;
        EntityCoordinates destination = default;
        await Server.WaitPost(() =>
        {
            var overseer = SSpawnAtPosition(_overseer, At(map, 0, 5));
            form = SSpawnAtPosition(Combat, At(map, 0, 1));
            destination = At(map, 11, 1);
            Rally(overseer, destination);
        });

        await RunUntil(600, () => X(form) > 3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(X(form), Is.InRange(3f, 8f), "The form should be on its way.");
            var htnSystem = SEntMan.System<HTNSystem>();
            htnSystem.SetHTNEnabled((form, SComp<HTNComponent>(form)), false);
            Assert.That(HasDestination(form), Is.True, "An interrupted form forgot where it was going.");
            htnSystem.SetHTNEnabled((form, SComp<HTNComponent>(form)), true);
        });

        await RunUntil(900, () => !HasDestination(form));
        await Server.WaitAssertion(() =>
            Assert.That(Distance(form, destination), Is.LessThan(2f), "The form should have arrived."));
    }

    [Test]
    public async Task SecondRallyOrderRedirectsAWalkingForm()
    {
        var map = await CreateRoom(14, 10);
        EntityUid overseer = default;
        EntityUid form = default;
        EntityCoordinates second = default;
        await Server.WaitPost(() =>
        {
            overseer = SSpawnAtPosition(_overseer, At(map, 0, 9));
            form = SSpawnAtPosition(Combat, At(map, 0, 1));
            Rally(overseer, At(map, 11, 1));
        });

        await RunUntil(600, () => X(form) > 3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(X(form), Is.InRange(3f, 8f), "The form should be on its way.");
            second = At(map, 4, 8);
            Rally(overseer, second);
        });

        await RunUntil(900, () => !HasDestination(form));
        await Server.WaitAssertion(() =>
        {
            Assert.That(HasDestination(form), Is.False, "The form never arrived.");
            Assert.That(Distance(form, second), Is.LessThan(2f), "The second order was lost.");
        });
    }

    [Test]
    public async Task NewFormsWaitBeforeUsingAbilities()
    {
        var map = await CreateRoom(9, 9);
        EntityUid overseer = default;
        await Server.WaitPost(() => overseer = SSpawnAtPosition(LiveOverseer, At(map, 4, 4)));
        var interval = 0f;
        await Server.WaitPost(() => interval = (float)SComp<KsFloodAbilityUserComponent>(overseer).UseInterval.TotalSeconds);

        await RunSeconds(interval * 0.8f);
        await Server.WaitAssertion(() =>
            Assert.That(CountConstructors(), Is.Zero, "A new form should wait before using an ability."));

        await RunSeconds(interval * 0.2f + 2f);
        await Server.WaitAssertion(() =>
            Assert.That(CountConstructors(), Is.GreaterThan(0), "It should then use one."));
    }

    [Test]
    public async Task FactionsThatStartFightsAreAtWarWithTheFlood()
    {
        await Server.WaitAssertion(() =>
        {
            var factionSystem = SEntMan.System<NpcFactionSystem>();
            var protoManager = Server.ProtoMan;
            Assert.Multiple(() =>
            {
                foreach (var factionId in protoManager.Index(FloodFaction).Hostile)
                {
                    var faction = protoManager.Index(factionId);
                    // One with no enemies never starts a fight.
                    if (faction.Hostile.Count == 0)
                        continue;

                    Assert.That(factionSystem.IsFactionHostile(faction.ID, FloodFaction.Id), Is.True,
                        $"{faction.ID} does not fight back against the Flood.");
                    Assert.That(faction.Hostile.Any(other => other != FloodFaction), Is.True,
                        $"{faction.ID} lost its other enemies.");
                }
            });
        });
    }

    private void AssertOrderOver(EntityUid form)
    {
        var board = SComp<HTNComponent>(form).Blackboard;
        Assert.That(SEntMan.HasComponent<KsFloodOrderedComponent>(form), Is.False, "The order should have ended.");
        Assert.That(board.ContainsKey(NPCBlackboard.CurrentOrderedTarget, SEntMan), Is.False);
        Assert.That(board.ContainsKey(NPCBlackboard.FollowTarget, SEntMan), Is.False);
        Assert.That(board.ContainsKey(KsFloodCoordinationSystem.FocusKey, SEntMan), Is.False);
        Assert.That(SComp<KsFloodAssignmentComponent>(form).GuardPosition, Is.Not.Null, "The hive should have it back.");
    }

    private int CountConstructors()
    {
        var count = 0;
        var query = SEntMan.EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var formComponent))
        {
            if (formComponent.Form == KsFloodFormKind.Constructor)
                count++;
        }

        return count;
    }

    // Whatever the forms fight by themselves, humanoid or not, and nothing else.
    [TestCase("MobCarp", true)]
    [TestCase("MobMouse", false)]
    public async Task OrderOnATileAttacksWhatFormsFight(string prototype, bool attacked)
    {
        var map = await CreateRoom(12, 5);
        await Server.WaitAssertion(() =>
        {
            var overseer = SSpawnAtPosition(_overseer, At(map, 0, 4));
            var form = SSpawnAtPosition(Combat, At(map, 2, 2));
            SEntMan.System<NPCSystem>().SleepNPC(form);
            var target = SSpawnAtPosition(prototype, At(map, 8, 2));

            Rally(overseer, At(map, 8, 2));

            var board = SComp<HTNComponent>(form).Blackboard;
            Assert.That(SEntMan.HasComponent<KsFloodOrderedComponent>(form), Is.True, "The order was not taken.");
            Assert.That(board.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out var targetUid, SEntMan),
                Is.EqualTo(attacked));
            if (attacked)
                Assert.That(targetUid, Is.EqualTo(target));
        });
    }

    // Mirrored, so that whichever side is looked up first cannot pass for the closest.
    [TestCase(1f)]
    [TestCase(-1f)]
    public async Task OrderOnATileAttacksTheClosestEnemy(float side)
    {
        var map = await CreateRoom(12, 5);
        await Server.WaitAssertion(() =>
        {
            var overseer = SSpawnAtPosition(_overseer, At(map, 0, 4));
            var form = SSpawnAtPosition(Combat, At(map, 2, 2));
            SEntMan.System<NPCSystem>().SleepNPC(form);
            var target = At(map, 8, 2);
            var closest = SSpawnAtPosition(Human, target.Offset(new Vector2(0.1f * side, 0f)));
            SSpawnAtPosition(Human, target.Offset(new Vector2(-0.6f * side, 0f)));

            Rally(overseer, target);

            Assert.That(SComp<HTNComponent>(form).Blackboard.TryGetValue<EntityUid>(
                NPCBlackboard.CurrentOrderedTarget, out var targetUid, SEntMan), Is.True, "The order was not taken.");
            Assert.That(targetUid, Is.EqualTo(closest));
        });
    }

    // As a player pointing at an enemy.
    private void PointAt(EntityUid overseer, EntityUid target)
    {
        var ev = new AfterPointedAtEvent(target);
        SEntMan.EventBus.RaiseLocalEvent(overseer, ref ev);
    }

    // As a player using the order action on a tile.
    private void Rally(EntityUid overseer, EntityCoordinates target)
        => SEntMan.EventBus.RaiseLocalEvent(overseer, (object)new KsFloodOrderActionEvent { Performer = overseer, Target = target });

    private bool HasDestination(EntityUid uid)
        => SComp<HTNComponent>(uid).Blackboard.ContainsKey(NPCBlackboard.FollowTarget, SEntMan);

    private float X(EntityUid uid)
        => SComp<TransformComponent>(uid).LocalPosition.X;

    private float Distance(EntityUid uid, EntityCoordinates coordinates)
        => (SComp<TransformComponent>(uid).LocalPosition - coordinates.Position).Length();

    private async Task<TestMapData> CreateRoom(int width, int height)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < width; x++)
            for (var y = 0; y < height; y++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            // Without gravity mobs drift.
            var gravityComponent = SEntMan.EnsureComponent<GravityComponent>(map.Grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(map.Grid.Owner, gravityComponent);
        });
        return map;
    }

    private EntityCoordinates At(TestMapData map, int x, int y)
        => SEntMan.System<SharedMapSystem>().GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

    // Ticks the server until the condition holds, checked on the server thread between ticks.
    private async Task RunUntil(int maxTicks, Func<bool> condition)
    {
        var met = false;
        for (var tick = 0; tick < maxTicks && !met; tick++)
        {
            await Server.WaitRunTicks(1);
            await Server.WaitPost(() => met = condition());
        }
    }
}
