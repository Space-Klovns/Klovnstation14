#nullable enable
using System.Linq;
using Content.Server._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureTests
{
    [TestCase("image")] [TestCase("tile")]
    public async Task SourceWorkLedgerKeepsFailedPreparationConsumptionAcrossAttempts(string mode)
    {
        await AssertOnServer(() => WithSource(CopySource(allFloor: true), (capture, project, bindings, root) =>
        {
            project = Project(PhysicalPortProject(project, root.Bytes, 0)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var layouts = Pair.Server.System<KsProcgenLayoutInstantiationSystem>(); var before = SEntMan.GetEntities().ToHashSet();
            var limits = new KsProcgenLayoutInstantiationBudgets();
            if (mode == "image")
            {
                Assert.That(layouts.TryPrepare(project, "Area", source, extraction!, 254, out var measured, out issue), Is.True, issue?.ToString());
                limits = limits with { MaximumImageCharacters = measured!.ImageCharacters - 1 };
            }
            else limits = limits with { MaximumSourceTileProbes = 4 };
            Assert.That(KsProcgenSourceWorkLedger.TryCreate(limits, 256, out var ledger), Is.True);
            var kind = mode == "image" ? KsProcgenSourceWorkKind.ImageCharacters : KsProcgenSourceWorkKind.SourceTileProbes;
            var previous = 0;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (mode == "image")
                {
                    Assert.That(layouts.TryPrepare(project, "Area", source, extraction!, 254, out var plan, out issue, sourceWork: ledger), Is.False);
                    Assert.That(plan, Is.Null);
                }
                else
                {
                    Assert.That(Pair.Server.System<KsProcgenRoomTerrainSystem>().TryPrepare(source, extraction!, "Room", new(1_000_000, 0), 0,
                        out var terrain, out issue, sourceWork: ledger), Is.False);
                    Assert.That(terrain, Is.Null);
                    if (attempt == 0) Assert.That(issue?.Code, Is.EqualTo("RoomTerrainTransformRange"));
                }
                Assert.That(ledger!.Used(kind), Is.GreaterThanOrEqualTo(previous));
                previous = ledger.Used(kind); Assert.That(previous, Is.GreaterThan(0));
                Assert.That(ledger.Used(KsProcgenSourceWorkKind.Allocations), Is.Zero);
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
            }
            Assert.That(ledger!.Used(kind), Is.LessThanOrEqualTo(ledger.Limit(kind)));
            Assert.That(ledger.Used(KsProcgenSourceWorkKind.RoomInstances), Is.EqualTo(mode == "image" ? 3 : 0));
        }));
    }

    [Test]
    public async Task SourceWorkLedgerSharesAllocationAndReferenceWorkThroughInitializationAndRetirement()
    {
        await AssertOnServer(() => WithSource(CopySource(allFloor: true), (capture, project, bindings, root) =>
        {
            project = Project(PhysicalPortProject(project, root.Bytes, 0)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            Assert.That(KsProcgenSourceWorkLedger.TryCreate(new(), 8, out var ledger), Is.True);
            var stages = Pair.Server.System<KsProcgenSourceStageSystem>(); var before = SEntMan.GetEntities().ToHashSet();
            var previousReferences = 0;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out var stage, out issue, sourceWork: ledger), Is.True, issue?.ToString());
                try
                {
                    Assert.That(ledger!.Used(KsProcgenSourceWorkKind.Allocations), Is.EqualTo((attempt + 1) * 4));
                    Assert.That(ledger.Used(KsProcgenSourceWorkKind.ReferenceReadback) - previousReferences, Is.EqualTo(stage!.ReferenceWorkUsed));
                    Assert.That(stages.TryInitialize(stage).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                    Assert.That(ledger.Used(KsProcgenSourceWorkKind.ReferenceReadback) - previousReferences, Is.EqualTo(stage.ReferenceWorkUsed));
                    previousReferences = ledger.Used(KsProcgenSourceWorkKind.ReferenceReadback);
                }
                finally { stages.Discard(stage!); }
                var unrelated = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
                Assert.That(ledger!.Used(KsProcgenSourceWorkKind.Allocations), Is.EqualTo((attempt + 1) * 4),
                    "An exited owned operation cannot meter later unrelated allocations.");
                SEntMan.DeleteEntity(unrelated);
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
            }
            Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out var exhausted, out issue, sourceWork: ledger), Is.False);
            Assert.That(exhausted, Is.Null); Assert.That(issue?.Code, Is.EqualTo("SourceStageSpawnBudget"));
            Assert.That(ledger!.Used(KsProcgenSourceWorkKind.Allocations), Is.EqualTo(8));
            Assert.That(ledger.Used(KsProcgenSourceWorkKind.ReferenceReadback), Is.EqualTo(previousReferences));
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [Test]
    public async Task SourceWorkLedgerRecordsCallbackAllocationOverrunEvenWhenNoStageIsRetained()
    {
        await AssertOnServer(() => WithSource(CopySource(allFloor: true), (capture, project, bindings, root) =>
        {
            project = Project(PhysicalPortProject(project, root.Bytes, 0)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            Assert.That(KsProcgenSourceWorkLedger.TryCreate(new(), 4, out var ledger), Is.True);
            var stages = Pair.Server.System<KsProcgenSourceStageSystem>(); var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>();
            var before = SEntMan.GetEntities().ToHashSet();
            callbacks.StartupAction = uid => SEntMan.SpawnEntity(null, SEntMan.GetComponent<TransformComponent>(uid).Coordinates);
            try
            {
                Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out var stage, out issue, sourceWork: ledger), Is.False);
                Assert.That(stage, Is.Null); Assert.That(ledger!.AllocationOverrun, Is.True);
                Assert.That(ledger.Used(KsProcgenSourceWorkKind.Allocations), Is.GreaterThan(4));
            }
            finally { callbacks.StartupAction = null; }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }
}
