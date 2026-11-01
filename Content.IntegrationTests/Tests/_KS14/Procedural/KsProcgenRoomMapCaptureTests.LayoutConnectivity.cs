#nullable enable
using System;
using System.Linq;
using System.Numerics;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureTests
{
    private static KsProcgenProjectSpec LayoutTransitProject(KsProcgenProject project, byte[] bytes, int turns,
        bool interiorRoot = false, bool emptyFirstSourceRow = false)
    {
        var spec = PhysicalPortProject(project, bytes, turns); var layouts = spec.Layouts!;
        var first = layouts.Rooms["Room"];
        if (interiorRoot) first.Cells.AddRange(new[] { new Vector2i(0, 1), new Vector2i(1, 1) });
        layouts.Rooms["Second"] = new()
        {
            SourceKey = first.SourceKey, ContentFingerprint = first.ContentFingerprint, SourceGridUid = first.SourceGridUid,
            SourceOrigin = first.SourceOrigin, Cells = first.Cells.ToList(),
            Ports = first.Ports.Select(port => new KsProcgenRoomPortSpec
                { Id = port.Id, Threshold = port.Threshold, OutwardNormal = port.OutwardNormal }).ToList(),
        };
        if (emptyFirstSourceRow) first.SourceOrigin = new(0, 1);
        var reservation = Enumerable.Range(-1, 6).Select(x => new Vector2i(x, 0)).ToList();
        if (interiorRoot) reservation.AddRange(Enumerable.Range(0, 4).Select(x => new Vector2i(x, 1)));
        var option = layouts.Families["Choice"].Options.Single(); option.ReservationCells = reservation;
        option.GenerateCells = new() { new(-1, 0), new(4, 0) };
        option.Members.Add(new() { Id = "Second", Room = "Second", Origin = new(2, 0) });
        spec.Areas["Area"].Request.Shape.Cells = reservation.Select(cell =>
            KsProcgenGeometry.TransformCell(cell, default, new(5, -2), turns)).ToList();
        if (interiorRoot) spec.Areas["Area"].Request.RootCells = new()
            { KsProcgenGeometry.TransformCell(new(0, 1), default, new(5, -2), turns) };
        return spec;
    }

    [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
    public async Task SourceLayoutConnectivitySharesOneFreshSceneAndIncludesOffPathInteriorRoots(int turns)
    {
        await AssertOnServer(() => WithSource(CopySource(allFloor: true).Replace("- proto: Paper", "- proto: ''").Replace("- proto: Table", "- proto: ''"),
            (capture, project, bindings, root) =>
        {
            project = Project(LayoutTransitProject(project, root.Bytes, turns, interiorRoot: true));
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var stages = Pair.Server.System<KsProcgenSourceStageSystem>(); var maps = Pair.Server.System<SharedMapSystem>();
            var fixtures = Pair.Server.System<KsProcgenRoomFixtureSystem>(); var before = SEntMan.GetEntities().ToHashSet();
            var outsideUid = maps.CreateMap(out var outsideId);
            var actor = SEntMan.SpawnEntity("KsProcgenRoomActorFixture", new EntityCoordinates(outsideUid, new Vector2(20, 20)));
            Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out var stage, out issue), Is.True, issue?.ToString());
            try
            {
                Assert.That(stage!.Rooms.Count, Is.EqualTo(2)); Assert.That(stage.Connectivity.Roots.Count, Is.EqualTo(1));
                Assert.That(stages.TryInitialize(stage).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                var original = SEntMan.GetComponent<TransformComponent>(actor).Coordinates; var used = stage.ReferenceWorkUsed;
                var report = fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main"); var observed = report.Observation;
                Assert.That(observed.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Observed), observed.Reason);
                Assert.That(report.ObservedRooms, Is.EqualTo(2)); Assert.That(report.Routing!.Status, Is.EqualTo(KsProcgenResidualStatus.PreliminaryReady));
                Assert.That(report.Routing.ReservedPassageCells, Is.EquivalentTo(stage.GeneratedCells));
                Assert.That(report.RoomPassages.Select(path => path.OwnerId).Distinct().Count(), Is.EqualTo(2));
                Assert.That(report.RoomPassages.SelectMany(path => path.Cells), Does.Contain(stage.Connectivity.Roots[0]));
                Assert.That(observed.ScannedEntities, Is.EqualTo(stage.SpawnedEntityCount));
                var single = fixtures.InspectSourceRoomTransit(stage, stage.Rooms[0].OwnerId, actor, "Main", out _);
                Assert.That(observed.ScannedEntities, Is.EqualTo(single.ScannedEntities));
                Assert.That(observed.ReferenceReadbackWork, Is.EqualTo(single.ReferenceReadbackWork), "Read the full source graph once for all rooms.");
                var exact = new KsProcgenSourceConnectivityBudgets { MaximumScannedEntities = observed.ScannedEntities,
                    MaximumReferenceReadbackWork = observed.ReferenceReadbackWork, MaximumFixturePairs = observed.FixturePairs,
                    MaximumExpandedCells = observed.ExpandedCells, MaximumFloorProbes = observed.FloorProbes,
                    MaximumWitnessSteps = observed.WitnessSteps, MaximumRouteExpandedCells = report.Routing.ExpandedCells,
                    MaximumRoutePassageSteps = report.Routing.PassageSteps };
                var repeated = fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main", budgets: exact);
                Assert.That(repeated.Observation.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Observed), repeated.Observation.Reason);
                Assert.That(repeated.RoomPassages.SelectMany(path => path.Cells), Is.EqualTo(report.RoomPassages.SelectMany(path => path.Cells)));
                foreach (var shortBudget in new[]
                {
                    exact with { MaximumScannedEntities = exact.MaximumScannedEntities - 1 },
                    exact with { MaximumReferenceReadbackWork = exact.MaximumReferenceReadbackWork - 1 },
                    exact with { MaximumExpandedCells = exact.MaximumExpandedCells - 1 },
                    exact with { MaximumFloorProbes = exact.MaximumFloorProbes - 1 },
                    exact with { MaximumWitnessSteps = exact.MaximumWitnessSteps - 1 },
                    exact with { MaximumRouteExpandedCells = exact.MaximumRouteExpandedCells - 1 },
                    exact with { MaximumRoutePassageSteps = exact.MaximumRoutePassageSteps - 1 },
                })
                {
                    var shortResult = fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main", budgets: shortBudget);
                    Assert.That(shortResult.Observation.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.BudgetExceeded), shortResult.Observation.Reason);
                    Assert.That(shortResult.RoomPassages, Is.Empty); Assert.That(shortResult.Observation.CardinalPaths, Is.Empty);
                    Assert.That(shortResult.Routing?.ReservedPassageCells.Count ?? 0, Is.Zero);
                }
                Assert.That(fixtures.InspectSourceLayoutConnectivity(stage, actor, "").Observation.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.InvalidInput));
                Assert.That(fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main", budgets: exact with { MaximumFixturePairs = -1 }).Observation.Status,
                    Is.EqualTo(KsProcgenRoomFixtureStatus.InvalidInput));
                Assert.That(stage.ReferenceWorkUsed, Is.EqualTo(used)); Assert.That(SEntMan.GetComponent<TransformComponent>(actor).Coordinates, Is.EqualTo(original));
                Assert.That(report.EngineAccessVerified || report.Published || report.ResidualMaterialized, Is.False);
            }
            finally { stages.Discard(stage!); maps.DeleteMap(outsideId); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [Test]
    public async Task SourceLayoutConnectivityDiscardsEarlierRoomPathsWhenALaterRoomIsBlocked()
    {
        await AssertOnServer(() => WithSource(CopySource(allFloor: true).Replace("- proto: Paper", "- proto: ''")
            .Replace("- proto: Table", "- proto: KsProcgenRoomObstacleFixture"), (capture, project, bindings, root) =>
        {
            project = Project(LayoutTransitProject(project, root.Bytes, 0, emptyFirstSourceRow: true)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var stages = Pair.Server.System<KsProcgenSourceStageSystem>(); var maps = Pair.Server.System<SharedMapSystem>();
            var before = SEntMan.GetEntities().ToHashSet(); var outsideUid = maps.CreateMap(out var outsideId);
            var actor = SEntMan.SpawnEntity("KsProcgenRoomActorFixture", new EntityCoordinates(outsideUid, new Vector2(20, 20)));
            Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out var stage, out issue), Is.True, issue?.ToString());
            try
            {
                Assert.That(stages.TryInitialize(stage!).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                var fixtures = Pair.Server.System<KsProcgenRoomFixtureSystem>(); var used = stage!.ReferenceWorkUsed;
                var report = fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main");
                Assert.That(report.Observation.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Rejected), report.Observation.Reason);
                Assert.That(report.ObservedRooms, Is.EqualTo(1)); Assert.That(report.RoomPassages, Is.Empty); Assert.That(report.Routing, Is.Null);
                Assert.That(report.Observation.FixturePairs, Is.GreaterThan(0));
                var exact = fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main",
                    budgets: new() { MaximumFixturePairs = report.Observation.FixturePairs });
                Assert.That(exact.Observation.Reason, Is.EqualTo(report.Observation.Reason));
                var shortResult = fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main",
                    budgets: new() { MaximumFixturePairs = report.Observation.FixturePairs - 1 });
                Assert.That(shortResult.Observation.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.BudgetExceeded)); Assert.That(shortResult.RoomPassages, Is.Empty);
                Assert.That(stage.ReferenceWorkUsed, Is.EqualTo(used)); Assert.That(stage.Active, Is.True);
            }
            finally { stages.Discard(stage!); maps.DeleteMap(outsideId); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [TestCase("uninitialized", "InvalidInitializedRoomScene")]
    [TestCase("foreign", "RoomSceneForeignEntity")]
    [TestCase("references", "RoomInstantiationReferenceBudget")]
    [TestCase("scan", "RoomEntityScanBudget")]
    [TestCase("no-ports", "UnsupportedSourceLayoutUnclassifiedRoom")]
    [TestCase("actor", "InvalidRoomActorInput")]
    public async Task SourceLayoutConnectivityRechecksSceneStateAndRejectsUnclassifiedRooms(string mode, string reason)
    {
        await AssertOnServer(() => WithSource(CopySource(allFloor: true).Replace("- proto: Paper", "- proto: ''").Replace("- proto: Table", "- proto: ''"),
            (capture, project, bindings, root) =>
        {
            var spec = LayoutTransitProject(project, root.Bytes, 0);
            if (mode == "no-ports") foreach (var room in spec.Layouts!.Rooms.Values) room.Ports.Clear();
            project = Project(spec); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var stages = Pair.Server.System<KsProcgenSourceStageSystem>(); var maps = Pair.Server.System<SharedMapSystem>();
            var before = SEntMan.GetEntities().ToHashSet(); var outsideUid = maps.CreateMap(out var outsideId);
            var actor = SEntMan.SpawnEntity("KsProcgenRoomActorFixture", new EntityCoordinates(outsideUid, new Vector2(20, 20)));
            Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out var stage, out issue), Is.True, issue?.ToString());
            try
            {
                Assert.That(stage!.Rooms.Count, Is.EqualTo(2));
                if (mode != "uninitialized") Assert.That(stages.TryInitialize(stage).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                var fixtures = Pair.Server.System<KsProcgenRoomFixtureSystem>();
                if (mode == "foreign")
                {
                    Assert.That(fixtures.InspectSourceLayoutConnectivity(stage, actor, "Main").Observation.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Observed));
                    SEntMan.SpawnEntity(null, new EntityCoordinates(stage.GridUid, Vector2.Zero));
                }
                var report = fixtures.InspectSourceLayoutConnectivity(stage, mode == "actor" ? EntityUid.Invalid : actor, "Main",
                    budgets: new() { MaximumScannedEntities = mode == "scan" ? 3 : 131_072,
                        MaximumReferenceReadbackWork = mode == "references" ? 0 : 262_144 });
                Assert.That(report.Observation.Reason, Is.EqualTo(reason)); Assert.That(report.RoomPassages, Is.Empty);
                Assert.That(report.Routing, Is.Null); Assert.That(stage.Active, Is.True);
            }
            finally { stages.Discard(stage!); maps.DeleteMap(outsideId); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }
}
