using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Population.Containers;
using Content.Shared._KS14.Extraction.Themes.Loot;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Population;

public sealed partial class KsRaidPopulationSystem
{
    [Dependency] private KsRaidLootContainerSystem _lootContainerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    ///     The containers of a room that its loot may go into: the fit ones already standing on its tiles (not the kept
    ///         clear ones), and the zone's own, put on free tiles by <see cref="KsRaidGeneratedContainer.ChancePerRoom"/>.
    ///         <paramref name="generated"/> receives the containers put there. Null when the room has none and the
    ///         zone's loot cannot go anywhere but the floor.
    /// </summary>
    private KsRaidLootContainerPool? PrepareContainers(
        KsRaidPopulationRun run,
        KsRaidRoom room,
        KsRaidLootContainers settings,
        List<Vector2i> candidates,
        List<KsRaidSpawn> generated)
    {
        if (settings.Share <= 0f)
            return null;

        var pool = _lootContainerSystem.GatherPool(run.Grid, room.Tiles, settings, kept: run.Reserved);
        foreach (var entry in settings.Generated)
        {
            if (run.Random.NextDouble() >= entry.ChancePerRoom)
                continue;

            if (TrySpawnOnFreeTile(run, entry.Prototype, candidates) is not { } uid)
                break;

            generated.Add(new KsRaidSpawn(uid, KsRaidSpawnKind.Container));
            _lootContainerSystem.TryAdd(pool, uid);
        }

        return pool.Containers.Count > 0 ? pool : null;
    }

    /// <summary>
    ///     Spawns a loot item into a container of the room by the zone's share, else on a free tile. Null when it
    ///         goes nowhere because the room has no free tile left.
    /// </summary>
    private EntityUid? TrySpawnLoot(
        KsRaidPopulationRun run,
        EntProtoId prototype,
        List<Vector2i> candidates,
        KsRaidLootContainerPool pool)
    {
        if (!KsRaidLootContainerSystem.HasRoom(pool) || run.Random.NextDouble() >= pool.Settings.Share)
            return TrySpawnOnFreeTile(run, prototype, candidates);

        // Made at a container, so it is on the raid map whichever way it ends up.
        var item = SpawnAtPosition(prototype, Transform(pool.Containers[0].Uid).Coordinates);
        if (_lootContainerSystem.TryInsert(item, pool, run.Random))
            return item;

        if (!TryTakeTiles(run, candidates, 1, out var tiles))
        {
            Del(item);
            return null;
        }

        _transformSystem.SetCoordinates(item, _mapSystem.GridTileToLocal(run.Grid.Owner, run.Grid.Comp, tiles[0]));
        return item;
    }
}
