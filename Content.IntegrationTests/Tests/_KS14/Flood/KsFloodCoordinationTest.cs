using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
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
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Combat = "KsFloodCombat";
    private static readonly EntProtoId Infector = "KsFloodInfector";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Overseer = "KsFloodOverseer";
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

            var a = SSpawnAtPosition(Combat, At(2, 2));
            var b = SSpawnAtPosition(Combat, At(4, 2));
            var enemy = SSpawnAtPosition(Human, At(2, 4));
            var other = SSpawnAtPosition(Human, At(4, 4));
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

            SSpawnAtPosition(Overseer, At(3, 3));
            var a = SSpawnAtPosition(Combat, At(2, 2));
            var b = SSpawnAtPosition(Combat, At(4, 2));
            var aBoard = SComp<HTNComponent>(a).Blackboard;
            var bBoard = SComp<HTNComponent>(b).Blackboard;
            var flood = SEntMan.System<KsFloodCoordinationSystem>();
            flood.CoordinateHive();

            Assert.That(aBoard.TryGetValue<EntityCoordinates>(KsFloodCoordinationSystem.GuardPositionKey, out var first, SEntMan), Is.True);
            Assert.That(bBoard.TryGetValue<EntityCoordinates>(KsFloodCoordinationSystem.GuardPositionKey, out var second, SEntMan), Is.True);
            Assert.That(first, Is.Not.EqualTo(second));
            Assert.That(first, Is.Not.EqualTo(At(3, 3)));
            Assert.That(second, Is.Not.EqualTo(At(3, 3)));

            var enemy = SSpawnAtPosition(Human, At(3, 5));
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

            var a = SSpawnAtPosition(Infector, At(2, 2));
            var b = SSpawnAtPosition(Infector, At(4, 2));
            var firstHuman = SSpawnAtPosition(Human, At(2, 4));
            var secondHuman = SSpawnAtPosition(Human, At(4, 4));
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

            Assert.That(aBoard.TryGetValue<EntityUid>(KsFloodCoordinationSystem.CorpseClaimKey, out var aCorpse, SEntMan), Is.True);
            Assert.That(bBoard.TryGetValue<EntityUid>(KsFloodCoordinationSystem.CorpseClaimKey, out var bCorpse, SEntMan), Is.True);
            Assert.That(new[] { aCorpse, bCorpse }, Is.EquivalentTo(new[] { firstHuman, secondHuman }));
            Assert.That(utility.GetEntities(aBoard, "KsFloodNearbyCorpses").GetHighest(), Is.EqualTo(aCorpse));
            Assert.That(utility.GetEntities(bBoard, "KsFloodNearbyCorpses").GetHighest(), Is.EqualTo(bCorpse));

            state.ChangeMobState(aCorpse, MobState.Alive);
            flood.CoordinateHive();
            Assert.That(aBoard.TryGetValue<EntityUid>(KsFloodCoordinationSystem.CorpseClaimKey, out var newA, SEntMan), Is.True);
            Assert.That(bBoard.TryGetValue<EntityUid>(KsFloodCoordinationSystem.CorpseClaimKey, out var newB, SEntMan), Is.True);
            Assert.That(new[] { newA, newB }, Is.EquivalentTo(new[] { bCorpse, animal }));
        });
    }
}
