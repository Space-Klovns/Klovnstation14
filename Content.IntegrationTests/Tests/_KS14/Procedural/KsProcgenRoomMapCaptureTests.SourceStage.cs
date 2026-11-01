#nullable enable
using System;
using System.Linq;
using System.Threading;
using Content.Server._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureTests
{
    [TestCase(false)] [TestCase(true)]
    public async Task OwnedSourceStagePausesEveryLoadedAliasBeforeStartupAndRejectsCallbackUnpause(bool unpause)
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"), (capture, project, bindings, root) =>
        {
            project = Project(LayoutProjectSpec(project, root.Bytes)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var system = Pair.Server.System<KsProcgenSourceStageSystem>();
            var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>(); var calls = 0;
            callbacks.StartupAction = uid =>
            {
                calls++;
                var targetUid = SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(uid).Target;
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(uid).EntityPaused, Is.True);
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(targetUid).EntityPaused, Is.True,
                    "Even not-yet-started aliases must be paused before the first startup callback.");
                if (unpause) Pair.Server.System<MetaDataSystem>().SetEntityPaused(uid, false);
            };
            var before = SEntMan.GetEntities().ToHashSet(); KsProcgenSourceStage? stage = null;
            try
            {
                Assert.That(system.TryGenerate(project, "Area", source, extraction!, out stage, out issue,
                    budgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 100 } }), Is.EqualTo(!unpause), issue?.ToString());
                Assert.That(calls, Is.EqualTo(unpause ? 1 : 4));
                if (unpause)
                {
                    Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationMemberDrift"));
                    Assert.That(stage, Is.Null);
                }
            }
            finally { callbacks.StartupAction = null; if (stage != null) system.Discard(stage); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [TestCase("grid-map")] [TestCase("grid-rotation")] [TestCase("map-rotation")]
    [TestCase("split")] [TestCase("unpause")] [TestCase("deleted-member")]
    [TestCase("foreign-copy-reference")] [TestCase("external-deletion")]
    public async Task OwnedSourceStageFreezesProvenanceAndCleansEscapedMembers(string mode)
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"), (capture, project, bindings, root) =>
        {
            project = Project(LayoutProjectSpec(project, root.Bytes)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var system = Pair.Server.System<KsProcgenSourceStageSystem>(); var maps = Pair.Server.System<SharedMapSystem>();
            var before = SEntMan.GetEntities().ToHashSet();
            var outsideUid = maps.CreateMap(out var outsideId, runMapInit: false); maps.SetPaused(outsideId, true);
            Assert.That(system.TryGenerate(project, "Area", source, extraction!, out var stage, out issue,
                budgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 100 } }), Is.True, issue?.ToString());
            try
            {
                var transforms = Pair.Server.System<SharedTransformSystem>();
                switch (mode)
                {
                    case "grid-map": transforms.SetCoordinates(stage!.GridUid, new EntityCoordinates(outsideUid, default)); break;
                    case "grid-rotation": transforms.SetLocalRotation(stage!.GridUid, Angle.FromDegrees(90)); break;
                    case "map-rotation": transforms.SetLocalRotation(stage!.MapUid, Angle.FromDegrees(90)); break;
                    case "split": SEntMan.GetComponent<MapGridComponent>(stage!.GridUid).CanSplit = true; break;
                    case "unpause": maps.SetPaused(stage!.MapId, false); break;
                    case "deleted-member": SEntMan.DeleteEntity(stage!.Rooms[0].Instance.Members[2]); break;
                    case "foreign-copy-reference":
                        SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(stage!.Rooms[0].Instance.Members[10]).Target = stage.Rooms[1].Instance.Members[2];
                        break;
                    case "external-deletion":
                        var escapedUid = stage!.Rooms[0].Instance.Members[2];
                        transforms.SetCoordinates(escapedUid, new EntityCoordinates(outsideUid, default));
                        maps.DeleteMap(stage.MapId);
                        Assert.That(SEntMan.EntityExists(escapedUid), Is.False);
                        break;
                }
                var result = system.TryInitialize(stage!);
                Assert.That(result.Status, Is.EqualTo(mode == "external-deletion" ? KsProcgenStageInitializationStatus.InvalidInput :
                    KsProcgenStageInitializationStatus.Rejected), result.IssueCode);
                Assert.That(stage!.Active, Is.False);
                Assert.That(maps.MapExists(outsideId), Is.True);
                Assert.That(maps.MapExists(stage.MapId), Is.False);
            }
            finally { system.Discard(stage!); maps.DeleteMap(outsideId); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [TestCase(false)] [TestCase(true)]
    public async Task OwnedSourceStageReferenceAllowanceIsSharedAcrossMaterializationAndBothInitializationAudits(bool oneShort)
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"), (capture, project, bindings, root) =>
        {
            project = Project(LayoutProjectSpec(project, root.Bytes)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var system = Pair.Server.System<KsProcgenSourceStageSystem>();
            Assert.That(system.TryGenerate(project, "Area", source, extraction!, out var measurement, out issue,
                budgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 100 } }), Is.True, issue?.ToString());
            int required;
            try
            {
                Assert.That(system.TryInitialize(measurement!).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                required = measurement!.ReferenceWorkUsed;
            }
            finally { system.Discard(measurement!); }
            var before = SEntMan.GetEntities().ToHashSet();
            Assert.That(system.TryGenerate(project, "Area", source, extraction!, out var stage, out issue,
                budgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 100 }, MaximumReferenceReadbackWork = required - (oneShort ? 1 : 0) }), Is.True, issue?.ToString());
            try
            {
                var result = system.TryInitialize(stage!);
                Assert.That(result.Status, Is.EqualTo(oneShort ? KsProcgenStageInitializationStatus.BudgetExceeded : KsProcgenStageInitializationStatus.Initialized), result.IssueCode);
                if (oneShort)
                {
                    Assert.That(result.IssueCode, Is.EqualTo("RoomInstantiationReferenceBudget"));
                    Assert.That(stage!.Active, Is.False);
                    Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
                }
                else Assert.That(stage!.ReferenceWorkUsed, Is.EqualTo(required));
            }
            finally { system.Discard(stage!); }
        }));
    }

    [TestCase(75, 3)] [TestCase(100, 4)]
    public async Task OwnedSourceStageInitializesWholeAlternativesThroughSharedLifecycle(int coverage, int rooms)
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"), (capture, project, bindings, root) =>
        {
            project = Project(LayoutProjectSpec(project, root.Bytes)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var system = Pair.Server.System<KsProcgenSourceStageSystem>();
            var ownership = Pair.Server.System<KsProcgenStageOwnershipSystem>();
            var maps = Pair.Server.System<SharedMapSystem>();
            var before = SEntMan.GetEntities().ToHashSet();
            root.Available = false;
            Assert.That(system.TryGenerate(project, "Area", source, extraction!, out var stage, out issue,
                budgets: new() { Packing = new() { PreferredPrefabCoveragePercent = coverage } }), Is.True, issue?.ToString());
            try
            {
                Assert.That(stage!.Rooms.Count, Is.EqualTo(rooms));
                Assert.That(stage.GeneratedCells.Count, Is.EqualTo(4 - rooms));
                Assert.That(stage.Rooms.Select(room => room.OptionId).Distinct().Count(), Is.EqualTo(1));
                Assert.That(stage.SpawnedEntityCount, Is.EqualTo(2 + 2 * rooms));
                Assert.That(ownership.Snapshot(KsProcgenStageKind.SourceLayout), Does.Contain(stage));
                Assert.That(maps.IsInitialized(stage.MapId), Is.False); Assert.That(maps.IsPaused(stage.MapId), Is.True);
                var priorWork = stage.ReferenceWorkUsed;
                var result = system.TryInitialize(stage);
                Assert.That(result.Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized), result.IssueCode);
                Assert.That(stage.ReferenceWorkUsed, Is.GreaterThan(priorWork));
                Assert.That(maps.IsInitialized(stage.MapId), Is.True); Assert.That(maps.IsPaused(stage.MapId), Is.True);
                Assert.That(system.TryInitialize(stage).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                Assert.That(stage.SpawnedEntityCount, Is.EqualTo(2 + 2 * rooms));
                var grid = SEntMan.GetComponent<MapGridComponent>(stage.GridUid);
                foreach (var cell in stage.GeneratedCells) Assert.That(maps.GetTileRef(stage.GridUid, grid, cell).Tile, Is.EqualTo(Tile.Empty));
                Assert.That(extraction!.ComponentReferencesVerified || extraction.CopyReady, Is.False);
            }
            finally { if (stage != null) system.Discard(stage); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }

    [TestCase("entity")] [TestCase("network")] [TestCase("map")]
    [TestCase("nested-value")] [TestCase("nested-key")] [TestCase("sequence")]
    [TestCase("tile")] [TestCase("tile-flags")] [TestCase("extra-tile")] [TestCase("frame")] [TestCase("unpaused-member")]
    [TestCase("extra-entity")] [TestCase("late-allocation-budget")]
    [TestCase("retire")] [TestCase("cancel")] [TestCase("unchanged")]
    public async Task OwnedSourceStageAuditsAfterMapInitAndRetiresTheWholeAttemptOnDrift(string mode)
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"), (capture, project, bindings, root) =>
        {
            project = Project(LayoutProjectSpec(project, root.Bytes)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var system = Pair.Server.System<KsProcgenSourceStageSystem>();
            var maps = Pair.Server.System<SharedMapSystem>();
            var before = SEntMan.GetEntities().ToHashSet();
            Assert.That(system.TryGenerate(project, "Area", source, extraction!, out var stage, out issue,
                maximumAllocations: 10, budgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 100 } }), Is.True, issue?.ToString());
            var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>(); var called = false;
            using var cancellation = new CancellationTokenSource();
            // Change a previously initialized room on the last room's callback, rather than
            // merely checking the room currently receiving MapInit.
            var first = stage!.Rooms[0].Instance.Members[10]; var count = 0;
            callbacks.MapInitAction = _ =>
            {
                count++;
                if (count != 4) return;
                called = true;
                switch (mode)
                {
                    case "tile": maps.SetTile((stage.GridUid, SEntMan.GetComponent<MapGridComponent>(stage.GridUid)), stage.Rooms[0].Instance.Terrain.Tiles[0].Cell, Tile.Empty); break;
                    case "tile-flags":
                        var placement = stage.Rooms[0].Instance.Terrain.Tiles[0]; var tile = placement.Tile;
                        maps.SetTile((stage.GridUid, SEntMan.GetComponent<MapGridComponent>(stage.GridUid)), placement.Cell,
                            new Tile(tile.TypeId, flags: (byte) (tile.Flags ^ 1), variant: tile.Variant, rotationMirroring: tile.RotationMirroring));
                        break;
                    case "unpaused-member": Pair.Server.System<MetaDataSystem>().SetEntityPaused(first, false); break;
                    case "extra-tile": maps.SetTile((stage.GridUid, SEntMan.GetComponent<MapGridComponent>(stage.GridUid)), new Vector2i(100, 100), stage.Rooms[0].Instance.Terrain.Tiles[0].Tile); break;
                    case "frame": Pair.Server.System<SharedTransformSystem>().SetLocalRotation(stage.GridUid, Angle.FromDegrees(90)); break;
                    case "extra-entity": case "late-allocation-budget":
                        var extra = SEntMan.SpawnEntity(null, new EntityCoordinates(stage.GridUid, default));
                        if (mode == "late-allocation-budget") SEntMan.DeleteEntity(extra);
                        break;
                    case "retire": SEntMan.RemoveComponent<KsProcgenStageSessionComponent>(stage.MapUid); break;
                    case "cancel": cancellation.Cancel(); break;
                    case "unchanged": break;
                    default: BreakReference(SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(first), mode, first); break;
                }
            };
            try
            {
                var result = system.TryInitialize(stage, cancellationToken: cancellation.Token);
                Assert.That(called, Is.True);
                Assert.That(result.Status, Is.EqualTo(mode == "unchanged" ? KsProcgenStageInitializationStatus.Initialized :
                    mode == "cancel" ? KsProcgenStageInitializationStatus.Cancelled :
                    mode is "extra-entity" or "late-allocation-budget" ? KsProcgenStageInitializationStatus.BudgetExceeded :
                    KsProcgenStageInitializationStatus.Rejected), result.IssueCode);
                Assert.That(stage.Active, Is.EqualTo(mode == "unchanged"));
                if (mode != "unchanged")
                {
                    Assert.That(maps.TryGetMap(stage.MapId, out _), Is.False);
                    Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
                }
            }
            finally { callbacks.MapInitAction = null; system.Discard(stage); }
        }));
    }

    [TestCase("cancel")] [TestCase("reference-budget")] [TestCase("actors")]
    public async Task OwnedSourceStageRejectsPreallocationFailuresWithoutLeakingAnyWorldState(string mode)
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"), (capture, project, bindings, root) =>
        {
            project = Project(LayoutProjectSpec(project, root.Bytes)); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            using var cancellation = new CancellationTokenSource(); if (mode == "cancel") cancellation.Cancel();
            var before = SEntMan.GetEntities().ToHashSet();
            Assert.That(Pair.Server.System<KsProcgenSourceStageSystem>().TryGenerate(project, "Area", source, extraction!, out var stage, out issue,
                maximumAllocations: mode == "actors" ? 2 : 32,
                budgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 100 }, MaximumReferenceReadbackWork = mode == "reference-budget" ? 0 : 262_144 },
                cancellationToken: cancellation.Token), Is.False);
            Assert.That(stage, Is.Null); Assert.That(issue, Is.Not.Null);
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }
}
