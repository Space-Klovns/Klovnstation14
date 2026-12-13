using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC.Pathfinding;
using Content.Shared.EntityTable;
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

    /// <summary>
    ///     Lays the spawns of <paramref name="rolls"/> draws of <paramref name="table"/> on <paramref name="lootTiles"/>,
    ///         shuffled with <paramref name="random"/> first, one to a tile. A spawn <paramref name="placeElsewhere"/>
    ///         takes (into a container, say) is not laid. At the first spawn with no tile left it stops, drawing no more.
    /// </summary>
    public static void LayLoot(
        IEntityManager entityManager,
        SharedMapSystem mapSystem,
        EntityTableSystem entityTableSystem,
        Entity<MapGridComponent> grid,
        EntityTablePrototype table,
        int rolls,
        List<Vector2i> lootTiles,
        System.Random random,
        Func<EntProtoId, bool>? placeElsewhere = null)
    {
        KsRaidRandom.Shuffle(lootTiles, random);
        var next = 0;
        for (var roll = 0; roll < rolls; roll++)
        {
            foreach (var prototype in entityTableSystem.GetSpawns(table, random))
            {
                if (placeElsewhere != null && placeElsewhere(prototype))
                    continue;

                if (next >= lootTiles.Count)
                    return;

                entityManager.SpawnAtPosition(prototype, mapSystem.GridTileToLocal(grid.Owner, grid.Comp, lootTiles[next++]));
            }
        }
    }
}
