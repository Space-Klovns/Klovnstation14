#nullable enable
using System.Linq;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenOwnedStageTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task PreparedOwnedWriterStopsAfterCallbacksInvalidateItsFrame(bool unpause)
    {
        await AssertOnServer(() =>
        {
            var before = SEntMan.GetEntities().ToHashSet(); var stages = Pair.Server.System<KsProcgenOwnedStageSystem>();
            var hook = Pair.Server.System<KsProcgenTileAllocationTestSystem>(); var maps = Pair.Server.System<SharedMapSystem>();
            var callbacks = 0;
            try
            {
                hook.TileAction = () =>
                {
                    hook.TileAction = null; callbacks++;
                    var gridUid = SEntMan.GetEntities().Except(before).Single(uid => SEntMan.HasComponent<MapGridComponent>(uid));
                    if (unpause) maps.SetPaused(SEntMan.GetComponent<TransformComponent>(gridUid).MapID, false);
                    else SEntMan.GetComponent<MapGridComponent>(gridUid).CanSplit = true;
                };
                var result = Generate(Strip(3));
                Assert.That(result.Status, Is.EqualTo(KsProcgenOwnedStageStatus.Rejected), result.Issue?.Code);
                Assert.That(callbacks, Is.EqualTo(1)); Assert.That(result.Stage, Is.Null);
                Assert.That(stages.RetainedStageCount, Is.Zero);
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
            }
            finally { hook.TileAction = null; stages.DiscardAll(); }
        });
    }

    [TestCase("success")]
    [TestCase("conflict")]
    [TestCase("context")]
    [TestCase("budget")]
    public async Task PreparedOwnedSceneSharesOwnedFrameWithoutOverwritingExistingContent(string mode)
    {
        await AssertOnServer(() =>
        {
            var stages = Pair.Server.System<KsProcgenOwnedStageSystem>(); var before = SEntMan.GetEntities().ToHashSet();
            var failure = stages.PrepareScene(Strip(3), "KsProcgenNoDoorThemeFixture", out var prepared, planningBudgets: Planning());
            Assert.That(failure, Is.Null, failure?.Issue?.Code);
            var operations = Pair.Server.System<KsProcgenPreviewOperationSystem>(); var owner = new object();
            var maps = Pair.Server.System<SharedMapSystem>(); var allocations = new List<EntityUid>();
            var mapId = MapId.Nullspace; var mapUid = EntityUid.Invalid;
            Assert.That(operations.TryEnter(owner), Is.True);
            try
            {
                operations.SetCapture(owner, allocations);
                mapUid = maps.CreateMap(out mapId, runMapInit: false); maps.SetPaused(mapId, true);
                var grid = maps.CreateGridEntity(mapId); grid.Comp.CanSplit = false;
                var tileId = Pair.Server.ResolveDependency<ITileDefinitionManager>()["FloorSteel"].TileId;
                maps.SetTile(grid.Owner, grid.Comp, new Vector2i(9, 0), new Tile(tileId));
                var neighborUid = SEntMan.SpawnEntity("KsProcgenRoomEmptyFixture", new EntityCoordinates(grid.Owner, new Vector2(9.5f, 0.5f)));
                var baseline = SEntMan.GetEntities().ToHashSet();
                if (mode == "context")
                {
                    operations.SetCapture(owner, null);
                    failure = prepared!.Place(stages, grid.Owner, allocations, 256, out var refused);
                    Assert.That(failure?.Status, Is.EqualTo(KsProcgenOwnedStageStatus.InvalidInput));
                    Assert.That(refused, Is.Null); operations.SetCapture(owner, allocations);
                }
                if (mode == "budget")
                {
                    failure = prepared!.Place(stages, grid.Owner, allocations, 2, out var refused);
                    Assert.That(failure?.Status, Is.EqualTo(KsProcgenOwnedStageStatus.BudgetExceeded));
                    Assert.That(refused, Is.Null);
                }
                if (mode == "conflict") maps.SetTile(grid.Owner, grid.Comp, new Vector2i(2, 0), new Tile(tileId));
                failure = prepared!.Place(stages, grid.Owner, allocations, 256, out var placed);
                if (mode == "conflict")
                {
                    Assert.That(failure?.Issue?.Code, Is.EqualTo("OwnedSceneTerrainConflict"));
                    Assert.That(placed, Is.Null);
                    Assert.That(maps.GetTileRef(grid.Owner, grid.Comp, new Vector2i(0, 0)).Tile.TypeId, Is.Zero);
                    Assert.That(maps.GetTileRef(grid.Owner, grid.Comp, new Vector2i(1, 0)).Tile.TypeId, Is.Zero);
                    Assert.That(maps.GetTileRef(grid.Owner, grid.Comp, new Vector2i(2, 0)).Tile.TypeId, Is.EqualTo(tileId));
                }
                else
                {
                    Assert.That(failure, Is.Null, failure?.Issue?.Code);
                    Assert.That(placed!.FrameUid, Is.EqualTo(grid.Owner));
                    Assert.That(placed.Entities, Is.Empty); Assert.That(placed.Assemblies, Is.Empty);
                    Assert.That(maps.GetFilledTileCount(grid), Is.EqualTo(4));
                }
                Assert.That(maps.GetTileRef(grid.Owner, grid.Comp, new Vector2i(9, 0)).Tile.TypeId, Is.EqualTo(tileId));
                Assert.That(SEntMan.EntityExists(neighborUid), Is.True);
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(baseline));
                failure = prepared.Place(stages, grid.Owner, allocations, 256, out var repeated);
                Assert.That(failure?.Issue?.Code, Is.EqualTo("PreparedOwnedSceneConsumed")); Assert.That(repeated, Is.Null);
            }
            finally
            {
                operations.SetCapture(owner, null);
                try { Pair.Server.System<KsProcgenStageOwnershipSystem>().Cleanup(mapId, mapUid, allocations); }
                finally { operations.Exit(owner); }
            }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        });
    }

    [TestCase("request")]
    [TestCase("cancel-before")]
    [TestCase("cancel-allocation")]
    [TestCase("wrong-owner")]
    public async Task PreparedOwnedSceneAllocatesNothingAndMaterializesOnlyOnce(string mode)
    {
        await AssertOnServer(() =>
        {
            var stages = Pair.Server.System<KsProcgenOwnedStageSystem>();
            var before = SEntMan.GetEntities().ToHashSet(); var request = Strip(3);
            var failure = stages.PrepareScene(request, "KsProcgenNoDoorThemeFixture", out var prepared,
                planningBudgets: Planning());
            Assert.That(failure, Is.Null, failure?.Issue?.ToString());
            Assert.That(prepared!.TerrainCells, Is.EqualTo(3));
            Assert.That(prepared.MemberCount, Is.Zero);
            Assert.That(stages.RetainedStageCount, Is.Zero);
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
            request.Shape.Cells.Clear();
            using var cancellation = new CancellationTokenSource();
            try
            {
                if (mode == "wrong-owner")
                {
                    var refused = prepared.Materialize(new KsProcgenOwnedStageSystem(), CancellationToken.None);
                    Assert.That(refused.Issue?.Code, Is.EqualTo("PreparedOwnedSceneOwnerMismatch"));
                    Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
                }
                if (mode == "cancel-before")
                {
                    cancellation.Cancel();
                    var cancelled = stages.MaterializePrepared(prepared, cancellationToken: cancellation.Token);
                    Assert.That(cancelled.Status, Is.EqualTo(KsProcgenOwnedStageStatus.Cancelled));
                    Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
                }
                KsProcgenOwnedStageResult result;
                if (mode == "cancel-allocation")
                {
                    void CancelOnAllocation(Entity<MetaDataComponent> entity) => cancellation.Cancel();
                    SEntMan.EntityAdded += CancelOnAllocation;
                    try { result = stages.MaterializePrepared(prepared, cancellationToken: cancellation.Token); }
                    finally { SEntMan.EntityAdded -= CancelOnAllocation; }
                    Assert.That(result.Status, Is.EqualTo(KsProcgenOwnedStageStatus.Cancelled), result.Issue?.Code);
                    Assert.That(result.Stage, Is.Null);
                    Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
                }
                else
                {
                    result = stages.MaterializePrepared(prepared);
                    AssertPositioned(result);
                    Assert.That(result.Stage!.Request.CopyRequest().Shape.Cells.Count, Is.EqualTo(3));
                    Assert.That(stages.TryInitialize(result.Stage).Status, Is.EqualTo(KsProcgenOwnedStageStatus.InitializedPreview));
                    Assert.That(stages.Verify(result.Stage), Is.True);
                }
                var afterAttempt = SEntMan.GetEntities().ToHashSet();
                var repeated = stages.MaterializePrepared(prepared);
                Assert.That(repeated.Issue?.Code, Is.EqualTo("PreparedOwnedSceneConsumed"));
                Assert.That(repeated.Stage, Is.Null);
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(afterAttempt));
            }
            finally { stages.DiscardAll(); }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RejectedOwnedPreparationHasNoReceiptOrWorldWrites(bool cancelled)
    {
        await AssertOnServer(() =>
        {
            var stages = Pair.Server.System<KsProcgenOwnedStageSystem>(); var before = SEntMan.GetEntities().ToHashSet();
            using var cancellation = new CancellationTokenSource();
            if (cancelled) cancellation.Cancel();
            var failure = stages.PrepareScene(Strip(3), "KsProcgenNoDoorThemeFixture", out var prepared,
                planningBudgets: Planning(), stageBudgets: new() { MaximumTerrainCells = 2 },
                cancellationToken: cancellation.Token);
            Assert.That(failure?.Status, Is.EqualTo(cancelled ? KsProcgenOwnedStageStatus.Cancelled : KsProcgenOwnedStageStatus.BudgetExceeded));
            Assert.That(prepared, Is.Null);
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        });
    }
}
