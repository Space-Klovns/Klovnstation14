#nullable enable
using System;
using System.Collections.Generic;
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
    private static KsProcgenProjectSpec PhysicalPortProject(KsProcgenProject project, byte[] bytes, int turns, bool residualRing = false)
    {
        var spec = LayoutProjectSpec(project, bytes); var layouts = spec.Layouts!;
        layouts.Rooms.Remove("Other");
        layouts.Rooms["Room"].SourceOrigin = default;
        layouts.Rooms["Room"].Cells = new() { new(0, 0), new(1, 0) };
        layouts.Rooms["Room"].Ports = new()
        {
            new() { Id = "Left", Threshold = new(0, 0), OutwardNormal = new(-1, 0) },
            new() { Id = "Right", Threshold = new(1, 0), OutwardNormal = new(1, 0) },
        };
        var reservation = Enumerable.Range(residualRing ? -1 : 0, residualRing ? 3 : 1).SelectMany(y => Enumerable.Range(-1, 4)
            .Select(x => new Vector2i(x, y))).ToList();
        layouts.Families["Choice"] = new()
        {
            AllowedQuarterTurns = new() { turns }, Options = new()
            {
                new() { Id = "Ports", ReservationCells = reservation,
                    GenerateCells = reservation.Except(layouts.Rooms["Room"].Cells).ToList(),
                    Members = new() { new() { Id = "Only", Room = "Room" } } },
            },
        };
        spec.Areas["Area"].Request.Shape.Cells = reservation.Select(cell =>
            KsProcgenGeometry.TransformCell(cell, default, new(5, -2), turns)).ToList();
        return spec;
    }

    [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
    public async Task SourcePortsRetainTheirTransformsAndUseNativeCardinalSweepsWithoutMovingActors(int turns)
    {
        await AssertOnServer(() => WithSource(CopySource(allFloor: true).Replace("- proto: Paper", "- proto: ''").Replace("- proto: Table", "- proto: ''"), (capture, project, bindings, root) =>
        {
            project = Project(PhysicalPortProject(project, root.Bytes, turns)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var stages = Pair.Server.System<KsProcgenSourceStageSystem>(); var maps = Pair.Server.System<SharedMapSystem>();
            var before = SEntMan.GetEntities().ToHashSet(); var outsideUid = maps.CreateMap(out var outsideId);
            var actorUid = SEntMan.SpawnEntity("KsProcgenRoomActorFixture", new EntityCoordinates(outsideUid, new Vector2(20, 20)));
            Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out var stage, out issue), Is.True, issue?.ToString());
            try
            {
                Assert.That(stages.TryInitialize(stage!).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                var room = stage!.Rooms.Single(); Assert.That(room.Ports.Count, Is.EqualTo(2));
                var original = SEntMan.GetComponent<TransformComponent>(actorUid).Coordinates; var used = stage.ReferenceWorkUsed;
                var report = Pair.Server.System<KsProcgenRoomFixtureSystem>().CheckSourceRoomPorts(stage, room.OwnerId, actorUid);
                Assert.That(report.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Observed), report.Reason);
                Assert.That(report.ScannedEntities, Is.EqualTo(4)); Assert.That(report.ReferenceReadbackWork, Is.GreaterThan(0));
                Assert.That(report.ReachedTerminals, Is.EquivalentTo(room.Ports.Select(port => port.Threshold)));
                var fixtures = Pair.Server.System<KsProcgenRoomFixtureSystem>();
                KsProcgenRoomFixtureReport Observe(int scan, int references, int floor, int expanded) =>
                    fixtures.CheckSourceRoomPorts(stage, room.OwnerId, actorUid,
                        maximumScannedEntities: scan, maximumReferenceReadbackWork: references,
                        maximumFloorProbes: floor, maximumExpandedCells: expanded, maximumFixturePairs: report.FixturePairs);
                for (var repeat = 0; repeat < 3; repeat++)
                {
                    var exact = Observe(report.ScannedEntities, report.ReferenceReadbackWork, report.FloorProbes, report.ExpandedCells);
                    Assert.That(exact.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Observed), exact.Reason);
                    Assert.That((exact.ScannedEntities, exact.ReferenceReadbackWork, exact.FloorProbes, exact.ExpandedCells, exact.FixturePairs),
                        Is.EqualTo((report.ScannedEntities, report.ReferenceReadbackWork, report.FloorProbes, report.ExpandedCells, report.FixturePairs)));
                }
                var shortfalls = new[]
                {
                    Observe(report.ScannedEntities - 1, report.ReferenceReadbackWork, report.FloorProbes, report.ExpandedCells),
                    Observe(report.ScannedEntities, report.ReferenceReadbackWork - 1, report.FloorProbes, report.ExpandedCells),
                    Observe(report.ScannedEntities, report.ReferenceReadbackWork, report.FloorProbes - 1, report.ExpandedCells),
                    Observe(report.ScannedEntities, report.ReferenceReadbackWork, report.FloorProbes, report.ExpandedCells - 1),
                };
                foreach (var shortfall in shortfalls)
                {
                    Assert.That(shortfall.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.BudgetExceeded), shortfall.Reason);
                    Assert.That(shortfall.ReachedTerminals, Is.Empty);
                }
                var transit = fixtures.InspectSourceRoomTransit(stage, room.OwnerId, actorUid, "Main", out var passages);
                Assert.That(transit.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Observed), transit.Reason);
                Assert.That(transit.WitnessSteps, Is.GreaterThan(0)); Assert.That(passages.Count, Is.EqualTo(2));
                Assert.That(passages.All(path => path.OwnerId == room.OwnerId && path.NetworkId == "Main"), Is.True);
                var route = new KsProcgenRouteRequest { NetworkId = "Main" };
                route.Terminals.AddRange(room.Ports.SelectMany(port => new[] { port.Threshold, port.InsideApproach }));
                route.ReadOnlyPassages.AddRange(passages);
                var connected = KsProcgenRoutePlanner.Connect(route);
                Assert.That(connected.Status, Is.EqualTo(KsProcgenRouteStatus.Connected), connected.Issue?.Code);
                Assert.That(connected.ReservedCells, Is.Empty, "Native transit never authorizes excavation inside the source room.");
                var exactTransit = fixtures.InspectSourceRoomTransit(stage, room.OwnerId, actorUid, "Main", out var exactPaths,
                    maximumWitnessSteps: transit.WitnessSteps);
                Assert.That(exactTransit.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Observed), exactTransit.Reason);
                Assert.That(exactPaths.SelectMany(path => path.Cells), Is.EqualTo(passages.SelectMany(path => path.Cells)));
                var shortTransit = fixtures.InspectSourceRoomTransit(stage, room.OwnerId, actorUid, "Main", out var shortPaths,
                    maximumWitnessSteps: transit.WitnessSteps - 1);
                Assert.That(shortTransit.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.BudgetExceeded), shortTransit.Reason);
                Assert.That(shortPaths, Is.Empty); Assert.That(shortTransit.CardinalPaths, Is.Empty);
                Assert.That(shortTransit.ReachedTerminals, Is.Empty);
                Assert.That(fixtures.InspectSourceRoomTransit(stage, room.OwnerId, actorUid, "", out var badPaths).Reason,
                    Is.EqualTo("InvalidSourceTransitNetwork")); Assert.That(badPaths, Is.Empty);
                Assert.Throws<NotSupportedException>(() => ((IList<Vector2i>) passages[0].Cells)[0] = default);
                Assert.That(fixtures.CheckSourceRoomPorts(stage, "Missing", actorUid).Reason, Is.EqualTo("InvalidSourceRoomPorts"));
                Assert.That(fixtures.CheckSourceRoomPorts(null!, room.OwnerId, actorUid).Reason, Is.EqualTo("InvalidSourceRoomPorts"));
                Assert.That(fixtures.CheckSourceRoomPorts(stage, room.OwnerId, EntityUid.Invalid).Reason, Is.EqualTo("InvalidRoomActorInput"));
                Assert.That(fixtures.CheckSourceRoomPorts(stage, room.OwnerId, actorUid, maximumReferenceReadbackWork: -1).Reason,
                    Is.EqualTo("InvalidRoomFixtureBudget"));
                Assert.That(fixtures.CheckSourceRoomPorts(stage, room.OwnerId, actorUid, maximumReferenceReadbackWork: -1).Status,
                    Is.EqualTo(KsProcgenRoomFixtureStatus.InvalidInput));
                foreach (var port in room.Ports)
                {
                    Assert.That(port.RoomId, Is.EqualTo(room.OwnerId));
                    Assert.That(room.Instance.Terrain.Tiles.Select(tile => tile.Cell), Does.Contain(port.Threshold));
                    Assert.That(port.Threshold - port.OutwardNormal, Is.EqualTo(port.InsideApproach));
                    Assert.That(stage.GeneratedCells, Does.Contain(port.OutsideApproach));
                }
                Assert.Throws<NotSupportedException>(() => ((IList<KsProcgenPortGeometry>) room.Ports)[0] = room.Ports[0] with { Threshold = default });
                Assert.That(stage.ReferenceWorkUsed, Is.EqualTo(used));
                Assert.That(SEntMan.GetComponent<TransformComponent>(actorUid).Coordinates, Is.EqualTo(original));
                Assert.That(report.EngineAccessVerified || report.Published || extraction!.CopyReady, Is.False);
            }
            finally { stages.Discard(stage!); maps.DeleteMap(outsideId); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [TestCase("obstacle", "RoomActorTerminalsDisconnected")]
    [TestCase("bypass", "RoomActorTerminalsDisconnected")]
    [TestCase("scan", "RoomEntityScanBudget")]
    [TestCase("references", "RoomInstantiationReferenceBudget")]
    [TestCase("pairs", "RoomFixturePairBudget")]
    [TestCase("floor", "RoomFloorProbeBudget")]
    [TestCase("expanded", "RoomAccessExpandedBudget")]
    [TestCase("foreign", "RoomSceneForeignEntity")]
    [TestCase("drift", "InvalidInitializedRoomScene")]
    [TestCase("no-ports", "InvalidSourceRoomPorts")]
    [TestCase("uninitialized", "InvalidInitializedRoomScene")]
    public async Task SourcePortObserversRejectBlockersAndSceneDriftUnderSeparateBoundedAllowances(string mode, string expected)
    {
        var prototype = mode is "obstacle" or "pairs" or "bypass" ? "KsProcgenRoomObstacleFixture" : "";
        await AssertOnServer(() => WithSource(CopySource(allFloor: true).Replace("- proto: Paper", "- proto: ''").Replace("- proto: Table", "- proto: '" + prototype + "'"), (capture, project, bindings, root) =>
        {
            var spec = PhysicalPortProject(project, root.Bytes, 0, residualRing: mode == "bypass");
            if (mode == "no-ports") spec.Layouts!.Rooms["Room"].Ports.Clear();
            if (mode == "bypass")
            {
                // Empty source-row terrain creates a real alternate path above the blocked room.
                // The port observer must still keep this room's traversal inside its own mask.
                spec.Layouts!.Rooms["Bypass"] = new() { SourceKey = "test-room", ContentFingerprint = Fingerprint(root.Bytes),
                    SourceOrigin = new(0, 1), Cells = new() { new(0, 0), new(1, 0) } };
                var option = spec.Layouts.Families["Choice"].Options.Single();
                option.GenerateCells.RemoveAll(cell => cell.Y == 1 && cell.X is 0 or 1);
                option.Members.Add(new() { Id = "Bypass", Room = "Bypass", Origin = new(0, 1) });
            }
            project = Project(spec); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var stages = Pair.Server.System<KsProcgenSourceStageSystem>(); var maps = Pair.Server.System<SharedMapSystem>();
            var before = SEntMan.GetEntities().ToHashSet(); var outsideUid = maps.CreateMap(out var outsideId);
            var actorUid = SEntMan.SpawnEntity("KsProcgenRoomActorFixture", new EntityCoordinates(outsideUid, Vector2.Zero));
            Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out var stage, out issue), Is.True, issue?.ToString());
            try
            {
                Assert.That(stage!.Rooms.Count, Is.EqualTo(mode == "bypass" ? 2 : 1), "The fixture must select its source alternative, not the all-procedural fallback.");
                if (mode != "uninitialized")
                    Assert.That(stages.TryInitialize(stage!).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                var room = stage!.Rooms.Single(room => room.AssetId == "Room"); var used = stage.ReferenceWorkUsed;
                if (mode == "foreign") SEntMan.SpawnEntity(null, new EntityCoordinates(stage.GridUid, Vector2.Zero));
                if (mode == "drift") SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(room.Instance.Members[10]).Target = EntityUid.Invalid;
                var report = Pair.Server.System<KsProcgenRoomFixtureSystem>().CheckSourceRoomPorts(stage, room.OwnerId, actorUid,
                    maximumScannedEntities: mode == "scan" ? 3 : 131_072,
                    maximumReferenceReadbackWork: mode == "references" ? 0 : 262_144,
                    maximumFixturePairs: mode == "pairs" ? 0 : 16_384,
                    maximumFloorProbes: mode == "floor" ? 0 : 65_536,
                    maximumExpandedCells: mode == "expanded" ? 0 : 4096);
                Assert.That(report.Reason, Is.EqualTo(expected)); Assert.That(report.Status, Is.Not.EqualTo(KsProcgenRoomFixtureStatus.Observed));
                if (mode == "obstacle")
                {
                    var fixtures = Pair.Server.System<KsProcgenRoomFixtureSystem>();
                    Assert.That(report.FixturePairs, Is.GreaterThan(0));
                    var exact = fixtures.CheckSourceRoomPorts(stage, room.OwnerId, actorUid, maximumFixturePairs: report.FixturePairs);
                    Assert.That(exact.Reason, Is.EqualTo(expected)); Assert.That(exact.FixturePairs, Is.EqualTo(report.FixturePairs));
                    var shortfall = fixtures.CheckSourceRoomPorts(stage, room.OwnerId, actorUid, maximumFixturePairs: report.FixturePairs - 1);
                    Assert.That(shortfall.Reason, Is.EqualTo("RoomFixturePairBudget")); Assert.That(shortfall.ReachedTerminals, Is.Empty);
                }
                var transit = Pair.Server.System<KsProcgenRoomFixtureSystem>().InspectSourceRoomTransit(stage, room.OwnerId, actorUid,
                    "Main", out var failedPaths, maximumScannedEntities: mode == "scan" ? 3 : 131_072,
                    maximumReferenceReadbackWork: mode == "references" ? 0 : 262_144,
                    maximumFixturePairs: mode == "pairs" ? 0 : 16_384, maximumFloorProbes: mode == "floor" ? 0 : 65_536,
                    maximumExpandedCells: mode == "expanded" ? 0 : 4096);
                Assert.That(transit.Reason, Is.EqualTo(expected)); Assert.That(failedPaths, Is.Empty);
                Assert.That(transit.CardinalPaths, Is.Empty); Assert.That(transit.ReachedTerminals, Is.Empty);
                Assert.That(report.ReachedTerminals, Is.Empty); Assert.That(stage.ReferenceWorkUsed, Is.EqualTo(used));
                Assert.That(stage.Active, Is.True, "A read-only failed observation does not retire its caller's stage.");
            }
            finally { stages.Discard(stage!); maps.DeleteMap(outsideId); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }
}
