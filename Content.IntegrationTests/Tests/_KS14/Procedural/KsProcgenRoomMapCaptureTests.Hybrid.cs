#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureTests
{
    private static readonly Vector2i[] HybridCardinal = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    [TestCase("packing")] [TestCase("subdivision")] [TestCase("both")]
    public async Task HybridRetriesFreezeCallerBudgetsBeforeStartupCallbacks(string mutation)
    {
        await AssertOnServer(() => WithSource(CopySource(allFloor: true).Replace("- proto: Paper", "- proto: ''")
            .Replace("- proto: Table", "- proto: KsProcgenRoomObstacleFixture"), (capture, project, bindings, root) =>
        {
            var spec = PhysicalPortProject(project, root.Bytes, 0);
            var layouts = spec.Layouts!; var room = layouts.Rooms["Room"];
            layouts.Rooms["ClearRoom"] = new()
            {
                SourceKey = room.SourceKey, ContentFingerprint = room.ContentFingerprint,
                SourceOrigin = new(0, 1), Cells = room.Cells.ToList(),
                Ports = room.Ports.Select(port => new KsProcgenRoomPortSpec
                    { Id = port.Id, Threshold = port.Threshold, OutwardNormal = port.OutwardNormal }).ToList(),
            };
            room.ExteriorFacades = new() { new() { Cell = new(0, 0), OutwardNormal = new(0, 1) }, new() { Cell = new(1, 0), OutwardNormal = new(0, 1) } };
            var blocked = layouts.Families["Choice"].Options.Single(); blocked.Id = "Blocked";
            layouts.Families["Choice"].Options.Add(new()
            {
                Id = "Clear", ReservationCells = blocked.ReservationCells.ToList(), GenerateCells = blocked.GenerateCells.ToList(),
                Members = new() { new() { Id = "Only", Room = "ClearRoom" } },
            });
            project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, message: issue?.ToString());
            var stages = Pair.Server.System<KsProcgenHybridStageSystem>();
            var maps = Pair.Server.System<SharedMapSystem>();
            var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>();
            var preparation = new KsProcgenLayoutInstantiationBudgets();
            var alternatives = new List<int>();
            var planning = new KsProcgenOwnedPlanBudgets { MinimumRoomCells = 1, PreferredMaximumRoomCells = 64, AlternativeMaximumRoomCells = alternatives };
            var before = SEntMan.GetEntities().ToHashSet();
            var outsideUid = maps.CreateMap(out var outsideId);
            var actorUid = SEntMan.SpawnEntity("KsProcgenRoomActorFixture", new EntityCoordinates(outsideUid, new Vector2(20, 20)));
            var changed = false; KsProcgenHybridStage? stage = null;
            callbacks.StartupAction = _ =>
            {
                changed = true;
                if (mutation is "packing" or "both")
                {
                    preparation.Packing.MaxSearchNodes = 0; preparation.Packing.MaxCandidateProbes = 0;
                    preparation.Packing.MaxRejectionWork = 0;
                }
                if (mutation is "subdivision" or "both" && alternatives.Count == 0) alternatives.AddRange(Enumerable.Range(1, 64));
            };
            try
            {
                var result = stages.SearchGeometry(project, "Area", source, extraction!, actorUid,
                    sourceBudgets: preparation, planningBudgets: planning);
                stage = result.Stage;
                Assert.That(changed, Is.True);
                Assert.That(result.Status, Is.EqualTo(KsProcgenSourceSearchStatus.GeometryObserved), message: result.Issue?.ToString() ?? result.Connectivity?.Reason);
                Assert.That(result.Attempts, Is.EqualTo(2));
                Assert.That(result.Session!.RejectedCovers, Is.EqualTo(1));
                Assert.That(stage!.PackingDecision.Placements.Single().OptionId, Is.EqualTo("Clear"));
                Assert.That(stage.Rooms.Single().AssetId, Is.EqualTo("ClearRoom"));
            }
            finally
            {
                callbacks.StartupAction = null;
                if (stage != null) stages.Discard(stage);
                maps.DeleteMap(outsideId);
            }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [TestCase(0, "success")] [TestCase(1, "success")] [TestCase(2, "success")] [TestCase(3, "success")]
    [TestCase(0, "door")] [TestCase(0, "cancel")]
    public async Task HybridGeometrySearchConnectsGeneratedApproachesThroughCopiedRoomsWithoutMovingTheActor(int turns, string scenario)
    {
        await AssertOnServer(() => WithSource(CopySource(allFloor: true).Replace("- proto: Paper", "- proto: ''").Replace("- proto: Table", "- proto: ''"),
            (capture, project, bindings, root) =>
        {
            project = Project(PhysicalPortProject(project, root.Bytes, turns));
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, message: issue?.ToString());
            root.Available = false;
            var stages = Pair.Server.System<KsProcgenHybridStageSystem>();
            var maps = Pair.Server.System<SharedMapSystem>();
            var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>();
            var before = SEntMan.GetEntities().ToHashSet();
            var outsideUid = maps.CreateMap(out var outsideId);
            var actorUid = SEntMan.SpawnEntity("KsProcgenRoomActorFixture", new EntityCoordinates(outsideUid, new Vector2(20, 20)));
            var coordinates = SEntMan.GetComponent<TransformComponent>(actorUid).Coordinates;
            using var cancellation = new CancellationTokenSource();
            KsProcgenHybridStage? stage = null;
            try
            {
                if (scenario == "door") callbacks.StartupAction = uid => SEntMan.EnsureComponent<DoorComponent>(uid);
                if (scenario == "cancel") callbacks.StartupAction = _ => cancellation.Cancel();
                var result = stages.SearchGeometry(project, "Area", source, extraction!, actorUid,
                    planningBudgets: new() { MinimumRoomCells = 1, PreferredMaximumRoomCells = 64 },
                    cancellationToken: cancellation.Token);
                stage = result.Stage;
                Assert.That(result.Status, Is.EqualTo(scenario switch
                {
                    "door" => KsProcgenSourceSearchStatus.Unsupported,
                    "cancel" => KsProcgenSourceSearchStatus.Cancelled,
                    _ => KsProcgenSourceSearchStatus.GeometryObserved,
                }), message: result.Issue?.ToString() ?? result.Connectivity?.Reason);
                Assert.That(result.Attempts, Is.EqualTo(1));
                Assert.That(SEntMan.GetComponent<TransformComponent>(actorUid).Coordinates, Is.EqualTo(coordinates));
                if (scenario == "success")
                {
                    Assert.That(stage, Is.Not.Null); Assert.That(stage!.Generated.Count, Is.EqualTo(2));
                    Assert.That(result.Connectivity!.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Observed));
                    Assert.That(result.Connectivity.ReachedTerminals.Count, Is.EqualTo(4));
                    Assert.That(result.Connectivity.WitnessSteps, Is.GreaterThan(0));
                    Assert.That(result.Connectivity.CardinalPaths.All(path => path.Zip(path.Skip(1)).All(pair =>
                        Math.Abs(pair.First.X - pair.Second.X) + Math.Abs(pair.First.Y - pair.Second.Y) == 1)), Is.True);
                    Assert.That(stage.EngineAccessVerified || stage.Published, Is.False);
                }
                else
                {
                    Assert.That(stage, Is.Null);
                    if (scenario == "door") Assert.That(result.Connectivity?.Reason, Is.EqualTo("UnsupportedHybridOperationalDoorsRequired"));
                }
            }
            finally
            {
                callbacks.StartupAction = null;
                if (stage != null) stages.Discard(stage);
                maps.DeleteMap(outsideId);
            }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [TestCase(false)] [TestCase(true)]
    public async Task FailedGeometrySearchKeepsItsActiveCleanupHandleUntilContentionEnds(bool hybrid)
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"),
            (capture, project, bindings, root) =>
        {
            project = Project(LayoutProjectSpec(project, root.Bytes));
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, message: issue?.ToString());
            var operations = Pair.Server.System<KsProcgenPreviewOperationSystem>();
            var sourceStages = Pair.Server.System<KsProcgenSourceStageSystem>();
            var hybridStages = Pair.Server.System<KsProcgenHybridStageSystem>();
            var before = SEntMan.GetEntities().ToHashSet();
            var blocker = new object();
            KsProcgenSourceStage? copied = null; KsProcgenHybridStage? combined = null;
            var originalIssue = new KsProcgenIssue("FixtureFailure", "Preserve the failed attempt's diagnostic.");
            try
            {
                Func<KsProcgenStageHandle?> finish;
                KsProcgenStageHandle stage;
                if (hybrid)
                {
                    Assert.That(hybridStages.TryGenerate(project, "Area", source, extraction!, out combined, out issue,
                        sourceBudgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 75 } },
                        planningBudgets: new() { MinimumRoomCells = 1, PreferredMaximumRoomCells = 64 }), Is.True, message: issue?.ToString());
                    stage = combined!;
                    var result = new KsProcgenHybridSearchResult(KsProcgenSourceSearchStatus.EngineFailure, 3, null, null, null, null, originalIssue);
                    finish = () =>
                    {
                        result = hybridStages.FinishSearchCleanup(result, combined);
                        Assert.That(result.Status, Is.EqualTo(KsProcgenSourceSearchStatus.CleanupFailed));
                        Assert.That(result.Attempts, Is.EqualTo(3)); Assert.That(result.Issue, Is.SameAs(originalIssue));
                        return result.Stage;
                    };
                }
                else
                {
                    Assert.That(sourceStages.TryGenerate(project, "Area", source, extraction!, out copied, out issue,
                        budgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 100 } }), Is.True, message: issue?.ToString());
                    stage = copied!;
                    var result = new KsProcgenSourceSearchResult(KsProcgenSourceSearchStatus.EngineFailure, 3, null, null, null, null, originalIssue);
                    finish = () =>
                    {
                        result = sourceStages.FinishSearchCleanup(result, copied);
                        Assert.That(result.Status, Is.EqualTo(KsProcgenSourceSearchStatus.CleanupFailed));
                        Assert.That(result.Attempts, Is.EqualTo(3)); Assert.That(result.Issue, Is.SameAs(originalIssue));
                        return result.Stage;
                    };
                }
                Assert.That(operations.TryEnter(blocker), Is.True);
                Assert.That(finish(), Is.SameAs(stage));
                Assert.That(stage.Active, Is.True);
                operations.Exit(blocker);
                Assert.That(finish(), Is.Null);
                Assert.That(stage.Active, Is.False);
                Assert.That(Pair.Server.System<SharedMapSystem>().TryGetMap(stage.MapId, out _), Is.False);
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
            }
            finally
            {
                operations.Exit(blocker);
                if (copied is { Active: true }) sourceStages.Discard(copied);
                if (combined is { Active: true }) hybridStages.Discard(combined);
            }
        }));
    }

    [Test]
    public async Task HybridResidualTerrainAllowanceIsSharedAndFailsBeforeAnyWorldAllocation()
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"),
            (capture, project, bindings, root) =>
        {
            var spec = LayoutProjectSpec(project, root.Bytes);
            spec.Layouts!.Families["Choice"].Options.RemoveAll(option => option.Id != "L");
            spec.Layouts.Families["Choice"].AllowedQuarterTurns = new() { 0 };
            spec.Areas["Area"].Request.Shape.Cells.AddRange(new[] { new Vector2i(7, -2), new(8, -2), new(7, -1), new(8, -1) });
            project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, message: issue?.ToString());
            var before = SEntMan.GetEntities().ToHashSet();
            Assert.That(Pair.Server.System<KsProcgenHybridStageSystem>().TryGenerate(project, "Area", source, extraction!, out var stage, out issue,
                sourceBudgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 75 } },
                planningBudgets: new() { MinimumRoomCells = 1, PreferredMaximumRoomCells = 64 },
                generatedBudgets: new() { MaximumTerrainCells = 1 }), Is.False);
            Assert.That(issue?.Code, Is.EqualTo("HybridGeneratedTerrainBudget"));
            Assert.That(stage, Is.Null); Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [TestCase(false, 1)] [TestCase(true, 1)] [TestCase(false, 2)] [TestCase(true, 2)]
    public async Task HybridResidualsShareCapturedInputsAndDoNotBuildHullWallsAcrossCopiedRoomSeams(bool envelope, int copies)
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"),
            (capture, project, bindings, root) =>
        {
            var spec = LayoutProjectSpec(project, root.Bytes);
            spec.Layouts!.Families["Choice"].Options.RemoveAll(option => option.Id != "L");
            spec.Layouts.Families["Choice"].AllowedQuarterTurns = new() { 0 };
            spec.Content = new()
            {
                DocumentId = spec.DocumentId,
                Themes = new() { ["Hybrid"] = new() { Parent = "KsProcgenNoDoorThemeFixture", WallPacks = new() { new() { Pack = "HybridWalls" } } } },
                Walls = new() { ["HybridWalls"] = new() { Families = new() { new() { Id = "Steel", InteriorWall = "WallSolid", HullWall = "WallSolid" } } } },
            };
            spec.Areas["Area"].Theme = "Hybrid";
            var request = spec.Areas["Area"].Request;
            if (copies == 2) request.Shape.Cells.AddRange(new[] { new Vector2i(7, -2), new(8, -2), new(7, -1), new(8, -1) });
            request.SizeMix = new() { new() { Id = "Small", MinCells = 1, MaxCells = 1, TargetCount = copies } };
            var target = request.Shape.Cells.ToHashSet();
            if (envelope) request.Shape.EnvelopeCells = target.SelectMany(cell => HybridCardinal.Select(step => cell + step))
                .Where(cell => !target.Contains(cell)).Distinct().ToList();
            project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, message: issue?.ToString());
            root.Available = false;
            var system = Pair.Server.System<KsProcgenHybridStageSystem>();
            var before = SEntMan.GetEntities().ToHashSet();
            KsProcgenHybridStage? stage = null;
            try
            {
                Assert.That(system.TryGenerate(project, "Area", source, extraction!, out stage, out issue,
                    sourceBudgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 75 } },
                    planningBudgets: new() { MinimumRoomCells = 1, PreferredMaximumRoomCells = 64 }),
                    Is.True, message: issue?.ToString());
                Assert.That(stage!.Rooms.Count, Is.EqualTo(3 * copies));
                Assert.That(stage.Generated.Count, Is.EqualTo(copies));
                var copiedCells = stage.Rooms.SelectMany(room => room.Instance.Terrain.Tiles.Select(tile => tile.Cell)).ToHashSet();
                foreach (var residual in stage.Generated)
                {
                    Assert.That(residual.Prototypes, Is.SameAs(extraction!.Definitions));
                    Assert.That(residual.FrameUid, Is.EqualTo(stage.GridUid));
                    Assert.That(residual.Request.CopyRequest().Shape.Cells.Count, Is.EqualTo(1));
                    Assert.That(residual.Scene.Floor.Intersect(copiedCells), Is.Empty);
                    Assert.That(residual.Scene.Entities.Where(entity => entity.Kind is KsProcgenOwnedSceneEntityKind.Wall or KsProcgenOwnedSceneEntityKind.Window)
                        .All(entity => !target.Contains(new Vector2i((int) MathF.Floor(entity.Position.X), (int) MathF.Floor(entity.Position.Y)))), Is.True);
                }
                Assert.That(stage.Generated.SelectMany(part => part.Scene.Floor).Concat(copiedCells), Is.EquivalentTo(target));
                Assert.That(stage.Generated.Sum(part => part.Request.CopyRequest().SizeMix.Sum(goal => goal.TargetCount)), Is.EqualTo(copies));
                var maps = Pair.Server.System<SharedMapSystem>();
                Assert.That(maps.GetFilledTileCount((stage.GridUid, SEntMan.GetComponent<MapGridComponent>(stage.GridUid))), Is.EqualTo(stage.TerrainCells));
                Assert.That(system.TryInitialize(stage).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                Assert.That(system.InspectScene(stage, 256, 262_144, out _, out _, out _), Is.Null);
                Assert.That(maps.IsPaused(stage.MapId), Is.True);
                Assert.That(stage.EngineAccessVerified || stage.GasClosureVerified || stage.Published, Is.False);
            }
            finally { if (stage != null) system.Discard(stage); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }
}
