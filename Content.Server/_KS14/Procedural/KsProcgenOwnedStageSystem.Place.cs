using System.Collections.ObjectModel;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenOwnedStageSystem
{
    [Dependency] private KsProcgenRoomTerrainSystem _roomTerrainSystem = default!;

    /// <summary>Write captured procedural content inside the caller's owned uninitialized frame.</summary>
    private KsProcgenOwnedStageResult? PlaceScene(KsProcgenOwnedScene scene, KsProcgenPrototypeManifest prototypes,
        KsProcgenOwnedInteriorResult proposal, Entity<MapGridComponent> grid, List<EntityUid> allocations,
        int maximumAllocations, out List<EntityUid> entities,
        out List<IReadOnlyDictionary<string, EntityUid>> assemblies, CancellationToken cancellationToken,
        bool preserveMatchingTiles = false)
    {
        entities = new(); assemblies = new();
        if (allocations.Count > maximumAllocations)
            return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageSpawnBudget", proposal: proposal);
        if (!_prototypeManifestSystem.Matches(prototypes, out var manifestIssue))
            return Failure(KsProcgenOwnedStageStatus.Rejected, manifestIssue!.Code, proposal: proposal);
        if (!_roomTerrainSystem.CheckContext(grid.Owner, allocations, maximumAllocations, out var contextIssue))
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, contextIssue!.Code, proposal: proposal);
        if (scene.EntityCount > maximumAllocations - allocations.Count)
            return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageSpawnBudget", proposal: proposal);
        // Check the entire destination first. A conflict late in the mask must not overwrite any
        // earlier cell from a copied room or another prepared scene in this transaction.
        foreach (var tile in scene.Tiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = _maps.GetTileRef(grid.Owner, grid.Comp, tile.Cell).Tile.TypeId;
            if (current != 0 && (!preserveMatchingTiles || current != tile.TileId))
                return Failure(KsProcgenOwnedStageStatus.Rejected, "OwnedSceneTerrainConflict", proposal: proposal);
        }
        var originalMapUid = Transform(grid.Owner).MapUid;
        var originalMapId = Transform(grid.Owner).MapID;
        var originalParentUid = Transform(grid.Owner).ParentUid;
        var originalPosition = Transform(grid.Owner).LocalPosition;
        var originalRotation = Transform(grid.Owner).LocalRotation;
        KsProcgenOwnedStageResult? ContextFailure()
        {
            if (allocations.Count > maximumAllocations)
                return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageSpawnBudget", proposal: proposal);
            if (!_roomTerrainSystem.CheckContext(grid.Owner, allocations, maximumAllocations, out var issue))
                return Failure(KsProcgenOwnedStageStatus.Rejected, issue!.Code, proposal: proposal);
            var transform = Transform(grid.Owner);
            return transform.MapUid != originalMapUid || transform.MapID != originalMapId || transform.ParentUid != originalParentUid ||
                transform.LocalPosition != originalPosition || transform.LocalRotation != originalRotation
                ? Failure(KsProcgenOwnedStageStatus.Rejected, "OwnedSceneFrameDrift", proposal: proposal) : null;
        }
        foreach (var tile in scene.Tiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ContextFailure() is { } contextFailure)
                return contextFailure;
            if (allocations.Count > maximumAllocations)
                return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageSpawnBudget", proposal: proposal);
            if (!_prototypeManifestSystem.MatchesBody(prototypes, KsProcgenPrototypeBodyKind.Tile, tile.PrototypeId, out manifestIssue))
                return Failure(KsProcgenOwnedStageStatus.Rejected, manifestIssue!.Code, proposal: proposal);
            var current = _maps.GetTileRef(grid.Owner, grid.Comp, tile.Cell).Tile.TypeId;
            if (current != 0)
            {
                if (preserveMatchingTiles && current == tile.TileId)
                    continue;
                return Failure(KsProcgenOwnedStageStatus.Rejected, "OwnedSceneTerrainConflict", proposal: proposal);
            }
            _maps.SetTile(grid.Owner, grid.Comp, tile.Cell, new Tile(tile.TileId));
            cancellationToken.ThrowIfCancellationRequested();
            if (ContextFailure() is { } afterTileContextFailure)
                return afterTileContextFailure;
            if (allocations.Count > maximumAllocations)
                return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageSpawnBudget", proposal: proposal);
        }
        if (!_prototypeManifestSystem.Matches(prototypes, out manifestIssue))
            return Failure(KsProcgenOwnedStageStatus.Rejected, manifestIssue!.Code, proposal: proposal);
        foreach (var entity in scene.Entities)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ContextFailure() is { } entityContextFailure) return entityContextFailure;
            if (allocations.Count >= maximumAllocations)
                return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageSpawnBudget", proposal: proposal);
            if (!_prototypeManifestSystem.MatchesBody(prototypes, KsProcgenPrototypeBodyKind.Entity, entity.PrototypeId, out manifestIssue))
                return Failure(KsProcgenOwnedStageStatus.Rejected, manifestIssue!.Code, proposal: proposal);
            var uid = _prototypeManifestSystem.SpawnCaptured(prototypes, entity.PrototypeId, new EntityCoordinates(grid.Owner, entity.Position));
            entities.Add(uid);
            if (!_prototypeManifestSystem.MatchesBody(prototypes, KsProcgenPrototypeBodyKind.Entity, entity.PrototypeId, out manifestIssue))
                return Failure(KsProcgenOwnedStageStatus.Rejected, manifestIssue!.Code, proposal: proposal);
            if (Transform(uid).NoLocalRotation && entity.QuarterTurns != 0)
                return Failure(KsProcgenOwnedStageStatus.Rejected, "OwnedStageRotationUnsupported", proposal: proposal);
            _transforms.SetLocalRotation(uid, KsProcgenRotation.ToEngineAngle(entity.QuarterTurns));
            cancellationToken.ThrowIfCancellationRequested();
            if (ContextFailure() is { } afterEntityContextFailure) return afterEntityContextFailure;
            if (allocations.Count > maximumAllocations)
                return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageSpawnBudget", proposal: proposal);
        }
        foreach (var assembly in scene.Assemblies)
        {
            if (ContextFailure() is { } contextFailure)
                return contextFailure;
            KsProcgenOwnedStageResult? callbackFailure = null;
            var members = new Dictionary<string, EntityUid>(StringComparer.Ordinal);
            var placementIssue = _placement.Place(assembly.Poses, grid.Owner, members, allocations,
                maximumAllocations, cancellationToken, validatePrototype: prototypeId => (callbackFailure = ContextFailure())?.Issue?.Code ?? (
                    _prototypeManifestSystem.MatchesBody(prototypes, KsProcgenPrototypeBodyKind.Entity, prototypeId, out var issue) ? null : issue!.Code),
                spawnCaptured: (prototypeId, coordinates) => _prototypeManifestSystem.SpawnCaptured(prototypes, prototypeId, coordinates));
            if (callbackFailure != null) return callbackFailure;
            if (placementIssue != null)
                return Failure(placementIssue.Status == KsProcgenAssemblyPlacementStatus.BudgetExceeded ?
                    KsProcgenOwnedStageStatus.BudgetExceeded : KsProcgenOwnedStageStatus.Rejected, placementIssue.Code, proposal: proposal);
            assemblies.Add(new ReadOnlyDictionary<string, EntityUid>(members));
        }
        if (ContextFailure() is { } finalContextFailure)
            return finalContextFailure;
        return null;
    }
    internal string? InspectPlaced(PlacedScene placed, bool afterMapInitialization)
    {
        if (!_prototypeManifestSystem.Matches(placed.Prototypes, out _)) return "OwnedStagePrototypeDrift";
        if (!TryComp<MapGridComponent>(placed.FrameUid, out var grid)) return "OwnedStageFrameDrift";
        foreach (var tile in placed.Scene.Tiles)
            if (_maps.GetTileRef(placed.FrameUid, grid, tile.Cell).Tile.TypeId != tile.TileId) return "OwnedStageTerrainDrift";
        return InspectSceneMembers(placed.Scene, placed.Prototypes, placed.FrameUid, placed.Entities, placed.Assemblies, afterMapInitialization);
    }

    private string? InspectSceneMembers(KsProcgenOwnedScene scene, KsProcgenPrototypeManifest prototypes,
        EntityUid frameUid, IReadOnlyList<EntityUid> entities,
        IReadOnlyList<IReadOnlyDictionary<string, EntityUid>> assemblies, bool initialized)
    {
        if (entities.Count != scene.Entities.Count || assemblies.Count != scene.Assemblies.Count)
            return "OwnedStageMemberCountDrift";
        var components = new KsProcgenPrototypeComponentAudit(prototypes, EntityManager, Factory);
        for (var index = 0; index < entities.Count; index++)
        {
            var uid = entities[index]; var expected = scene.Entities[index];
            if (!TryComp(uid, out MetaDataComponent? metadata) || metadata.EntityPrototype?.ID != expected.PrototypeId ||
                !TryComp(uid, out TransformComponent? transform) || transform.ParentUid != frameUid ||
                transform.LocalPosition != expected.Position || transform.LocalRotation != KsProcgenRotation.ToEngineAngle(expected.QuarterTurns))
                return "OwnedStageEntityDrift";
            if (!_prototypeManifestSystem.MatchesSnapshot(prototypes, metadata.EntityPrototype!, out _))
                return "OwnedStageInstancePrototypeDrift";
            if (components.Inspect(expected.PrototypeId, uid) is { } componentIssue) return componentIssue;
        }
        for (var index = 0; index < assemblies.Count; index++)
        {
            var issue = _placement.MembersIssue(scene.Assemblies[index].Poses, assemblies[index], frameUid, initialized);
            if (issue != null) return issue;
            foreach (var uid in assemblies[index].Values)
            {
                if (!TryComp(uid, out MetaDataComponent? metadata) || metadata.EntityPrototype == null ||
                    !_prototypeManifestSystem.MatchesSnapshot(prototypes, metadata.EntityPrototype, out _))
                    return "OwnedStageInstancePrototypeDrift";
                if (components.Inspect(metadata.EntityPrototype.ID, uid) is { } componentIssue) return componentIssue;
            }
        }
        return null;
    }

}
