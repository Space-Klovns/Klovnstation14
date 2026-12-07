using System.Numerics;
using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenHybridStageSystem
{
    private string? Inspect(KsProcgenHybridStage stage, CancellationToken cancellationToken)
    {
        var work = new KsProcgenReferenceReadbackWork(maximum: Math.Max(0, stage.MaximumReferenceWork - stage.ReferenceWorkUsed),
            cancellationToken: cancellationToken, sourceWork: stage.SourceWork);
        try { return Inspect(stage, stage.MaxSpawnedEntities, work, cancellationToken, out _, out _); }
        finally { stage.ChargeReferenceWork(work.Used); }
    }

    private string? InspectForElectrical(KsProcgenHybridStage stage, int maximumScannedEntities,
        out List<EntityUid> members, out int scannedEntities)
    {
        var work = new KsProcgenReferenceReadbackWork(maximum: Math.Max(0, stage.MaximumReferenceWork - stage.ReferenceWorkUsed),
            sourceWork: stage.SourceWork);
        try { return Inspect(stage, maximumScannedEntities, work, CancellationToken.None, out members, out scannedEntities); }
        finally { stage.ChargeReferenceWork(work.Used); }
    }

    internal string? InspectScene(KsProcgenHybridStage stage, int maximumScannedEntities, int maximumReferenceWork,
        out List<EntityUid> members, out int scannedEntities, out int referenceWorkUsed)
    {
        members = new(); scannedEntities = 0; referenceWorkUsed = 0;
        if (stage == null || !_ownership.Owns(stage) || stage.InitializationPhase != KsProcgenStageInitializationPhase.Initialized)
            return "InvalidInitializedHybridScene";
        if (maximumScannedEntities is < 1 or > 131_072 || maximumReferenceWork is < 0 or > 4_194_304)
            return "InvalidHybridSceneBudget";
        var work = new KsProcgenReferenceReadbackWork(maximum: maximumReferenceWork, sourceWork: stage.SourceWork);
        try { return Inspect(stage, maximumScannedEntities, work, CancellationToken.None, out members, out scannedEntities); }
        finally { referenceWorkUsed = work.Used; }
    }

    private string? Inspect(KsProcgenHybridStage stage, int maximumScannedEntities, KsProcgenReferenceReadbackWork work,
        CancellationToken cancellationToken, out List<EntityUid> members, out int scannedEntities)
    {
        members = new(); scannedEntities = 0; cancellationToken.ThrowIfCancellationRequested();
        var initialized = stage.InitializationPhase == KsProcgenStageInitializationPhase.Initialized;
        if (!stage.Active || stage.WasRetained && !_ownership.Owns(stage)) return "HybridStageNotOwned";
        if (stage.SourceWork?.AllocationOverrun == true || stage.SpawnedEntityCount > stage.MaxSpawnedEntities)
            return "HybridStageAllocationBudget";
        var mapUid = stage.MapUid;
        if (!_maps.TryGetMap(stage.MapId, out var actualMapUid) || actualMapUid != mapUid || Terminating(mapUid) ||
            EntityManager.IsQueuedForDeletion(mapUid) || !TryComp<MapComponent>(mapUid, out var map) || !map.MapPaused ||
            !_maps.IsPaused(stage.MapId) || _maps.IsInitialized(stage.MapId) != initialized ||
            Transform(mapUid).LocalPosition != Vector2.Zero || Transform(mapUid).LocalRotation != Angle.Zero)
            return "HybridStageMapDrift";
        if (!TryComp<MapGridComponent>(stage.GridUid, out var grid) || grid.CanSplit || grid.TileSize != 1 ||
            Terminating(stage.GridUid) || EntityManager.IsQueuedForDeletion(stage.GridUid) ||
            !TryComp(stage.GridUid, out TransformComponent? frame) || frame.ParentUid != mapUid ||
            frame.MapUid != mapUid || frame.MapID != stage.MapId || frame.LocalPosition != Vector2.Zero || frame.LocalRotation != Angle.Zero ||
            _maps.GetFilledTileCount((stage.GridUid, grid)) != stage.TerrainCells)
            return "HybridStageFrameDrift";
        if (!_definitions.Matches(stage.Extraction.Definitions, out var issue)) return issue!.Code;
        var membershipIssue = _ownership.InspectMapMembers(stage, Math.Min(stage.MaxSpawnedEntities, maximumScannedEntities),
            "HybridStage", out members, out scannedEntities, sourceWork: stage.SourceWork);
        if (membershipIssue != null) return membershipIssue;
        if (!stage.HasExactMembers(members)) return "HybridStageMemberDrift";
        foreach (var uid in stage.SpawnedEntities)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Exists(uid) && (!stage.HasMember(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                !TryComp(uid, out MetaDataComponent? metadata) || !metadata.EntityPaused ||
                metadata.EntityLifeStage != (initialized ? EntityLifeStage.MapInitialized : EntityLifeStage.Initialized)))
                return "HybridStageMemberDrift";
        }
        foreach (var room in stage.Rooms)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_terrain.VerifyTiles(room.Instance.Terrain, (stage.GridUid, grid), out issue, cancellationToken: cancellationToken) ||
                !_rooms.VerifyGraph(stage.Extraction, room.AssetId, stage.GridUid, room.Instance.Origin, room.Instance.QuarterTurns,
                    room.Instance.Members, out issue, cancellationToken: cancellationToken,
                    afterMapInitialization: initialized, referenceWork: work)) return issue!.Code;
        }
        foreach (var part in stage.Generated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (part.FrameUid != stage.GridUid) return "HybridStageGeneratedFrameDrift";
            if (_generated.InspectPlaced(part, initialized) is { } generatedIssue) return generatedIssue;
        }
        var requiredCorners = stage.Generated.SelectMany(part =>
            part.Proposal.Structure!.SourceHull!.Boundary!.UnresolvedCorners);
        if (_layouts.InspectHullCorners((stage.GridUid, grid), stage.Rooms, members, stage.SourceWork,
                cancellationToken, requiredCorners: requiredCorners) is { } hullIssue)
            return hullIssue;
        if (stage.ElectricalPlacement is { } electrical)
        {
            if (!_definitions.Matches(electrical.Prototypes, out var electricalIssue)) return electricalIssue!.Code;
            var components = new KsProcgenPrototypeComponentAudit(electrical.Prototypes, EntityManager, Factory, work: work);
            var added = electrical.NewCables.ToHashSet();
            for (var index = 0; index < electrical.Entities.Count; index++)
            {
                var uid = electrical.Entities[index];
                if (!added.Contains(uid)) continue;
                var expected = electrical.Scene.Entities[index];
                if (!TryComp(uid, out MetaDataComponent? metadata) || metadata.EntityPrototype?.ID != expected.PrototypeId ||
                    !TryComp(uid, out TransformComponent? transform) || !transform.Anchored || transform.ParentUid != stage.GridUid ||
                    transform.LocalPosition != expected.Position || transform.LocalRotation != KsProcgenRotation.ToEngineAngle(expected.QuarterTurns))
                    return "HybridElectricalCablePlacementDrift";
                if (components.Inspect(expected.PrototypeId, uid) is { } componentIssue) return componentIssue;
            }
        }
        return _ownership.PauseIssue(stage, "HybridStage") ??
            _layouts.InspectPinnedBoundaries(stage.MapUid, (stage.GridUid, grid), stage.Rooms, members, stage.Connectivity,
                stage.SourceWork, cancellationToken);
    }
}
