#nullable enable
using System;
using System.Linq;
using System.Numerics;
using Content.Server._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureTests
{
    private static KsProcgenSourceConnectivityBudgets ObserverLimit(KsProcgenSourceWorkKind kind, int maximum) => kind switch
    {
        KsProcgenSourceWorkKind.SceneScans => new() { MaximumScannedEntities = maximum },
        KsProcgenSourceWorkKind.NativeExpandedCells => new() { MaximumExpandedCells = maximum },
        KsProcgenSourceWorkKind.FloorProbes => new() { MaximumFloorProbes = maximum },
        KsProcgenSourceWorkKind.WitnessSteps => new() { MaximumWitnessSteps = maximum },
        KsProcgenSourceWorkKind.RouteExpandedCells => new() { MaximumRouteExpandedCells = maximum },
        KsProcgenSourceWorkKind.RoutePassageSteps => new() { MaximumRoutePassageSteps = maximum },
        _ => new() { MaximumFixturePairs = maximum },
    };

    private static int ObservedWork(KsProcgenSourceConnectivityReport report, KsProcgenSourceWorkKind kind) => kind switch
    {
        KsProcgenSourceWorkKind.SceneScans => report.Observation.ScannedEntities,
        KsProcgenSourceWorkKind.NativeExpandedCells => report.Observation.ExpandedCells,
        KsProcgenSourceWorkKind.FloorProbes => report.Observation.FloorProbes,
        KsProcgenSourceWorkKind.WitnessSteps => report.Observation.WitnessSteps,
        KsProcgenSourceWorkKind.RouteExpandedCells => report.Routing!.ExpandedCells,
        KsProcgenSourceWorkKind.RoutePassageSteps => report.Routing!.PassageSteps,
        _ => report.Observation.FixturePairs,
    };

    [TestCase(nameof(KsProcgenSourceWorkKind.FixturePairs))]
    [TestCase(nameof(KsProcgenSourceWorkKind.SceneScans))]
    [TestCase(nameof(KsProcgenSourceWorkKind.NativeExpandedCells))]
    [TestCase(nameof(KsProcgenSourceWorkKind.FloorProbes))]
    [TestCase(nameof(KsProcgenSourceWorkKind.WitnessSteps))]
    [TestCase(nameof(KsProcgenSourceWorkKind.RouteExpandedCells))]
    [TestCase(nameof(KsProcgenSourceWorkKind.RoutePassageSteps))]
    public async Task SourceObserverLedgerSharesExactWorkAcrossRepeatedNativeChecks(string domain)
    {
        var kind = Enum.Parse<KsProcgenSourceWorkKind>(domain);
        var expected = kind == KsProcgenSourceWorkKind.FixturePairs ? KsProcgenRoomFixtureStatus.Rejected : KsProcgenRoomFixtureStatus.Observed;
        await AssertOnServer(() => WithSource(CopySource(allFloor: true).Replace("- proto: Paper", "- proto: ''").Replace("- proto: Table", kind == KsProcgenSourceWorkKind.FixturePairs ? "- proto: KsProcgenRoomObstacleFixture" : "- proto: ''"),
            (capture, project, bindings, root) =>
        {
            project = Project(LayoutTransitProject(project, root.Bytes, 0, interiorRoot: kind != KsProcgenSourceWorkKind.FixturePairs,
                emptyFirstSourceRow: kind == KsProcgenSourceWorkKind.FixturePairs)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var stages = Pair.Server.System<KsProcgenSourceStageSystem>(); var fixtures = Pair.Server.System<KsProcgenRoomFixtureSystem>();
            var maps = Pair.Server.System<SharedMapSystem>(); var before = SEntMan.GetEntities().ToHashSet();
            var outsideUid = maps.CreateMap(out var outsideId);
            var actor = SEntMan.SpawnEntity("KsProcgenRoomActorFixture", new EntityCoordinates(outsideUid, new Vector2(20, 20)));
            KsProcgenSourceStage Generate(KsProcgenSourceWorkLedger ledger)
            {
                Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out var stage, out issue, sourceWork: ledger), Is.True, issue?.ToString());
                Assert.That(stages.TryInitialize(stage!).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                return stage!;
            }
            try
            {
                Assert.That(KsProcgenSourceWorkLedger.TryCreate(new(), 256, out var measured), Is.True);
                var stage = Generate(measured!); int setup; int perObservation;
                try
                {
                    setup = measured!.Used(kind);
                    var report = fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main");
                    Assert.That(report.Observation.Status, Is.EqualTo(expected), report.Observation.Reason);
                    perObservation = ObservedWork(report, kind); Assert.That(perObservation, Is.GreaterThan(0));
                    Assert.That(measured.Used(kind) - setup, Is.EqualTo(perObservation));
                }
                finally { stages.Discard(stage); }
                foreach (var shortfall in new[] { 0, 1 })
                {
                    var cap = setup + 2 * perObservation - shortfall;
                    Assert.That(KsProcgenSourceWorkLedger.TryCreate(new(), 256, out var ledger,
                        connectivity: ObserverLimit(kind, cap)), Is.True);
                    stage = Generate(ledger!);
                    try
                    {
                        var first = fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main");
                        Assert.That(first.Observation.Status, Is.EqualTo(expected), first.Observation.Reason);
                        var second = fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main");
                        Assert.That(second.Observation.Status, Is.EqualTo(shortfall == 0 ? expected : KsProcgenRoomFixtureStatus.BudgetExceeded), second.Observation.Reason);
                        Assert.That(ledger!.Used(kind), Is.LessThanOrEqualTo(cap));
                        if (shortfall == 0) Assert.That(ledger.Used(kind), Is.EqualTo(cap));
                        else
                        {
                            Assert.That(second.RoomPassages, Is.Empty); Assert.That(second.Observation.CardinalPaths, Is.Empty);
                            Assert.That(second.Routing?.ReservedPassageCells.Count ?? 0, Is.Zero);
                        }
                    }
                    finally { stages.Discard(stage); }
                }
            }
            finally { maps.DeleteMap(outsideId); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }
}
