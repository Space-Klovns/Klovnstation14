using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Npc.Coordination;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodCoordinationSystem))]
public sealed class KsFloodCoordinationTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly EntProtoId _combat = KsFloodAiTest.CombatId;
    private readonly EntProtoId _infector = KsFloodAiTest.InfectorId;
    private readonly EntProtoId _human = KsFloodAiTest.HumanId;
    private readonly EntProtoId _overseer = KsFloodAiTest.OverseerId;

    private static readonly EntProtoId Mouse = "MobMouse";

    [Test]
    public async Task LocalCombatFormsChooseTheSameEnemyAndRespectManualOrders()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 7; x++)
            for (var y = 0; y < 7; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            EntityCoordinates At(int x, int y) => maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

            var a = SSpawnAtPosition(_combat, At(2, 2));
            var b = SSpawnAtPosition(_combat, At(4, 2));
            var enemy = SSpawnAtPosition(_human, At(2, 4));
            var other = SSpawnAtPosition(_human, At(4, 4));
            var aBoard = SComp<HTNComponent>(a).Blackboard;
            var bBoard = SComp<HTNComponent>(b).Blackboard;
            var flood = SEntMan.System<KsFloodCoordinationSystem>();
            var utility = SEntMan.System<NPCUtilitySystem>();

            flood.CoordinateHive();
            Assert.That(aBoard.TryGetValue<EntityUid>(KsFloodCoordinationSystem.FocusKey, out var focusA, SEntMan), Is.True);
            Assert.That(bBoard.TryGetValue<EntityUid>(KsFloodCoordinationSystem.FocusKey, out var focusB, SEntMan), Is.True);
            Assert.That(focusA, Is.EqualTo(focusB), "Both fighters should engage the same enemy.");
            Assert.That(utility.GetEntities(aBoard, "NearbyMeleeTargets").GetHighest(), Is.EqualTo(focusA));
            Assert.That(utility.GetEntities(bBoard, "NearbyMeleeTargets").GetHighest(), Is.EqualTo(focusB));

            var ordered = focusA == enemy ? other : enemy;
            bBoard.SetValue(NPCBlackboard.CurrentOrderedTarget, ordered);
            flood.CoordinateHive();
            Assert.That(bBoard.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out var actualOrder, SEntMan), Is.True);
            Assert.That(actualOrder, Is.EqualTo(ordered));
            Assert.That(bBoard.GetValueOrDefault<EntityUid>(KsFloodCoordinationSystem.FocusKey, SEntMan), Is.EqualTo(ordered), "A manual order outranks automatic focus.");
        });
    }

    [Test]
    public async Task ANewEnemyIsSharedOutAtTheNextPass()
    {
        var map = await Pair.CreateTestMap();
        var elsewhere = await Pair.CreateTestMap();
        var maps = SEntMan.System<SharedMapSystem>();
        EntityCoordinates At(int x, int y) => maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));
        EntityUid form = default;
        EntityUid enemy = default;
        var interval = TimeSpan.FromSeconds(2);
        await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // The interval is only ever set by the hive's prototype.
            SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.CoordinationInterval = interval;
#pragma warning restore RA0002

            for (var x = 0; x < 7; x++)
            for (var y = 0; y < 7; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            form = SSpawnAtPosition(_combat, At(2, 2));
            enemy = SSpawnAtPosition(_human, At(2, 5));
        });

        // Stop right after a pass, so the next one is a whole interval away.
        var focused = false;
        for (var tick = 0; tick < Server.Timing.TickRate * 10 && !focused; tick++)
        {
            await Server.WaitRunTicks(1);
            await Server.WaitPost(() => focused = SComp<HTNComponent>(form).Blackboard
                .ContainsKey(KsFloodCoordinationSystem.FocusKey, SEntMan));
        }

        var intervalTicks = (int)(interval.TotalSeconds * Server.Timing.TickRate);
        EntityUid oldEnemy = default;
        await Server.WaitPost(() =>
        {
            Assert.That(focused, Is.True, "The hive never shared out the first enemy.");
            oldEnemy = enemy;
            // Out of reach rather than deleted, which the blackboard would hide at once.
            SEntMan.System<SharedTransformSystem>().SetCoordinates(enemy, elsewhere.GridCoords);
            enemy = SSpawnAtPosition(_human, At(4, 5));
        });
        await Server.WaitRunTicks(intervalTicks / 2);
        await Server.WaitAssertion(() => Assert.That(
            SComp<HTNComponent>(form).Blackboard.GetValueOrDefault<EntityUid>(KsFloodCoordinationSystem.FocusKey, SEntMan),
            Is.EqualTo(oldEnemy), "The hive made a pass before it was due."));

        await Server.WaitRunTicks(intervalTicks / 2 + 1);
        await Server.WaitAssertion(() => Assert.That(
            SComp<HTNComponent>(form).Blackboard.GetValueOrDefault<EntityUid>(KsFloodCoordinationSystem.FocusKey, SEntMan),
            Is.EqualTo(enemy), "The hive was slow to share out a new enemy."));
    }

    [Test]
    public async Task DefendersSpreadOutAndGiveUpPostsWhenAnEnemyAppears()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 7; x++)
            for (var y = 0; y < 7; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            EntityCoordinates At(int x, int y) => maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

            SSpawnAtPosition(_overseer, At(3, 3));
            var a = SSpawnAtPosition(_combat, At(2, 2));
            var b = SSpawnAtPosition(_combat, At(4, 2));
            var aBoard = SComp<HTNComponent>(a).Blackboard;
            var bBoard = SComp<HTNComponent>(b).Blackboard;
            var flood = SEntMan.System<KsFloodCoordinationSystem>();
            flood.CoordinateHive();

            Assert.That(aBoard.TryGetValue<EntityCoordinates>(KsFloodCoordinationSystem.GuardPositionKey, out var first, SEntMan), Is.True);
            Assert.That(bBoard.TryGetValue<EntityCoordinates>(KsFloodCoordinationSystem.GuardPositionKey, out var second, SEntMan), Is.True);
            Assert.That(first, Is.Not.EqualTo(second));
            Assert.That(first, Is.Not.EqualTo(At(3, 3)));
            Assert.That(second, Is.Not.EqualTo(At(3, 3)));

            var enemy = SSpawnAtPosition(_human, At(3, 5));
            flood.CoordinateHive();
            Assert.That(aBoard.ContainsKey(KsFloodCoordinationSystem.GuardPositionKey, SEntMan), Is.False);
            Assert.That(bBoard.ContainsKey(KsFloodCoordinationSystem.GuardPositionKey, SEntMan), Is.False);
            Assert.That(aBoard.TryGetValue<EntityUid>(KsFloodCoordinationSystem.FocusKey, out var target, SEntMan), Is.True);
            Assert.That(target, Is.EqualTo(enemy));
        });
    }

    [Test]
    public async Task InfectorsReserveDifferentHumanCorpsesAndReassignOnRevival()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 7; x++)
            for (var y = 0; y < 7; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            EntityCoordinates At(int x, int y) => maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

            var a = SSpawnAtPosition(_infector, At(2, 2));
            var b = SSpawnAtPosition(_infector, At(4, 2));
            var firstHuman = SSpawnAtPosition(_human, At(2, 4));
            var secondHuman = SSpawnAtPosition(_human, At(4, 4));
            var animal = SSpawnAtPosition(Mouse, At(3, 2));
            var state = SEntMan.System<MobStateSystem>();
            state.ChangeMobState(firstHuman, MobState.Dead);
            state.ChangeMobState(secondHuman, MobState.Dead);
            state.ChangeMobState(animal, MobState.Dead);

            var flood = SEntMan.System<KsFloodCoordinationSystem>();
            var utility = SEntMan.System<NPCUtilitySystem>();
            var aBoard = SComp<HTNComponent>(a).Blackboard;
            var bBoard = SComp<HTNComponent>(b).Blackboard;
            flood.CoordinateHive();

            Assert.That(flood.TryGetAssignedCorpse(a, out var aCorpse), Is.True);
            Assert.That(flood.TryGetAssignedCorpse(b, out var bCorpse), Is.True);
            Assert.That(new[] { aCorpse, bCorpse }, Is.EquivalentTo(new[] { firstHuman, secondHuman }));
            Assert.That(utility.GetEntities(aBoard, "KsFloodNearbyCorpses").GetHighest(), Is.EqualTo(aCorpse));
            Assert.That(utility.GetEntities(bBoard, "KsFloodNearbyCorpses").GetHighest(), Is.EqualTo(bCorpse));

            state.ChangeMobState(aCorpse, MobState.Alive);
            flood.CoordinateHive();
            Assert.That(flood.TryGetAssignedCorpse(a, out var newA), Is.True);
            Assert.That(flood.TryGetAssignedCorpse(b, out var newB), Is.True);
            Assert.That(new[] { newA, newB }, Is.EquivalentTo(new[] { bCorpse, animal }));
        });
    }
}
