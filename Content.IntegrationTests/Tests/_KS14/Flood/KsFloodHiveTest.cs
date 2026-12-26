using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodHiveSystem))]
public sealed class KsFloodHiveTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId Scout = "KsFloodScout";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";

    [Test]
    public async Task InfestationMilestones()
        => await Server.WaitAssertion(() =>
        {
            var hive = SEntMan.System<KsFloodHiveSystem>();
#pragma warning disable RA0002 // The hive has a fixed prototype.
            hive.EnsureHive().Comp.Stages =
            [
                new KsFloodStage { Carpet = 10, InfectedHosts = 3 },
                new KsFloodStage { Carpet = 30, InfectedHosts = 7 },
            ];
#pragma warning restore RA0002

            Assert.That(hive.GetStage(0, 0), Is.Zero);
            // Either measure reaches a stage on its own.
            Assert.That(hive.GetStage(9, 0), Is.Zero);
            Assert.That(hive.GetStage(10, 0), Is.EqualTo(1));
            Assert.That(hive.GetStage(29, 0), Is.EqualTo(1));
            Assert.That(hive.GetStage(30, 0), Is.EqualTo(2));
            Assert.That(hive.GetStage(0, 2), Is.Zero);
            Assert.That(hive.GetStage(0, 3), Is.EqualTo(1));
            Assert.That(hive.GetStage(0, 6), Is.EqualTo(1));
            Assert.That(hive.GetStage(0, 7), Is.EqualTo(2));
        });

    [Test]
    public async Task ScoutReservesLeadershipUntilRemoved()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var scout = SSpawnAtPosition(Scout, map.GridCoords);
            var candidate = SSpawnAtPosition(Constructor, map.GridCoords);
            var promote = CreatePromotion(candidate);
            SEntMan.EventBus.RaiseLocalEvent(candidate, promote);
            Assert.That(promote.Handled, Is.False);

            var place = new KsFloodPlaceActionEvent { Performer = scout };
            SEntMan.EventBus.RaiseLocalEvent(scout, place);
            Assert.That(place.Handled, Is.False, "An unoccupied scout cannot place an overseer.");

            SEntMan.QueueDeleteEntity(scout);
            SEntMan.EventBus.RaiseLocalEvent(candidate, promote);
            Assert.That(promote.Handled, Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(candidate), Is.True);
        });
    }

    internal static KsFloodEvolveActionEvent CreatePromotion(EntityUid candidateUid)
    {
        return new KsFloodEvolveActionEvent
        {
            Performer = candidateUid,
            Prototype = "KsFloodOverseer",
            NeedsLeadership = true,
        };
    }
}

// Killing an overseer sets a round-wide four-minute lockout. Discard the
// pair so a later test never inherits that round's leadership state.
[TestFixture]
[TestOf(typeof(KsFloodEvolutionSystem))]
public sealed class KsFloodRecoveryTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Fresh = true };

    private static readonly EntProtoId Overseer = "KsFloodOverseer";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";

    [Test]
    public async Task DeletingLoneOverseerDoesNotCreateHive()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var hive = SEntMan.System<KsFloodHiveSystem>();
            Assert.That(hive.TryGetHive(out _), Is.False);
            var overseer = SSpawnAtPosition(Overseer, map.GridCoords);
            SEntMan.DeleteEntity(overseer);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsFloodHiveSystem>().TryGetHive(out _), Is.False));
    }

    [Test]
    public async Task OverseerDeathBlocksNewlySpawnedSuccessor()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var overseer = SSpawnAtPosition(Overseer, map.GridCoords);
            var first = SSpawnAtPosition(Constructor, map.GridCoords);
            Assert.That(SComp<KsFloodFormComponent>(first).Silenced, Is.False);
            SEntMan.System<MobStateSystem>().ChangeMobState(overseer, MobState.Dead);
            Assert.That(SComp<KsFloodFormComponent>(first).Silenced, Is.True);

            var candidate = SSpawnAtPosition(Constructor, map.GridCoords);
            Assert.That(SComp<KsFloodFormComponent>(candidate).Silenced, Is.True);
            var promote = KsFloodHiveTest.CreatePromotion(candidate);
            SEntMan.EventBus.RaiseLocalEvent(candidate, promote);
            Assert.That(promote.Handled, Is.False);
            Assert.That(SEntMan.IsQueuedForDeletion(candidate), Is.False);
        });
    }
}
