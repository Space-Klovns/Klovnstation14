using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     Putting a hazard's fixture on a grid tile and marking the tiles it endangers; the one copy of what each hazard
///         did for itself.
/// </summary>
public static class KsRaidHazardPlacement
{
    /// <summary>
    ///     Spawns <paramref name="prototype"/> on <paramref name="tile"/> at <paramref name="rotation"/> and anchors it
    ///         (if the prototype did not anchor itself).
    /// </summary>
    public static EntityUid SpawnAnchored(
        IEntityManager entityManager,
        SharedMapSystem mapSystem,
        SharedTransformSystem transformSystem,
        Entity<MapGridComponent> grid,
        EntProtoId prototype,
        Vector2i tile,
        Angle rotation)
    {
        var coordinates = mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile);
        var uid = entityManager.SpawnAttachedTo(prototype, coordinates, rotation: rotation);

        var transformComponent = entityManager.GetComponent<TransformComponent>(uid);
        if (!transformComponent.Anchored)
            transformSystem.AnchorEntity((uid, transformComponent));

        return uid;
    }

    /// <summary>
    ///     Poses the source's dangers over <paramref name="area"/>; a source without the component logs an error naming
    ///         what the NPCs will do (<paramref name="consequence"/>, "the room" in "will walk into the room").
    /// </summary>
    public static void MarkDangerArea(
        EntityQuery<NpcTileDangerComponent> tileDangerQuery,
        PathfindingSystem pathfindingSystem,
        ISawmill log,
        EntityUid sourceUid,
        EntProtoId sourcePrototype,
        IEnumerable<Vector2i> area,
        string sourceKind,
        string consequence)
    {
        if (tileDangerQuery.TryComp(sourceUid, out var dangerComponent))
            pathfindingSystem.SetTileDangerArea((sourceUid, dangerComponent), area);
        else
            log.Error($"The {sourceKind} {sourcePrototype} has no {nameof(NpcTileDangerComponent)}: NPCs will walk into {consequence}");
    }
}
