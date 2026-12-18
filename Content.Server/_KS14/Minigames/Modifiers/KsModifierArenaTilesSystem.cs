using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.Minigames.Modifiers;

/// <summary>
///     Free-tile picking for an arena map, shared by the teleport, monster-pod, shelling and minefield modifiers so they
///         all respect the same "free" rule: a floor tile the fighters can reach from a spawn point (no space, lattice or
///         sealed room), with nothing impassable on it right now. What is reachable is found once per arena, before
///         anything a modifier spawns can block the way, and kept on the arena map.
/// </summary>
public sealed partial class KsModifierArenaTilesSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    /// <summary>A random free tile's centre on <paramref name="map"/>, or false when none is found.</summary>
    public bool TryPickFreeTile(EntityUid? map, out EntityCoordinates coordinates, int attempts = 20)
    {
        coordinates = default;
        if (map == null)
            return false;

        var tiles = GetReachableTiles(map.Value);
        if (tiles.Count == 0)
            return false;

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var tile = tiles[_random.Next(tiles.Count)];
            if (!IsFree(tile))
                continue;

            coordinates = CenterOf(tile);
            return true;
        }

        return false;
    }

    /// <summary>Every free tile on the map, for a modifier that wants the whole list (the minefield).</summary>
    public List<KsArenaTile> GetFreeTiles(EntityUid map)
    {
        var free = new List<KsArenaTile>();
        foreach (var tile in GetReachableTiles(map))
        {
            if (IsFree(tile))
                free.Add(tile);
        }

        return free;
    }

    /// <summary>The tiles of the map's spawn points.</summary>
    public HashSet<KsArenaTile> GetSpawnTiles(EntityUid map)
    {
        var tiles = new HashSet<KsArenaTile>();
        var query = EntityQueryEnumerator<KsDeathmatchSpawnPointComponent, TransformComponent>();
        while (query.MoveNext(out _, out var transform))
        {
            if (transform.MapUid == map && transform.GridUid is { } grid && _gridQuery.TryComp(grid, out var gridComp))
                tiles.Add(new KsArenaTile(grid, _map.LocalToTile(grid, gridComp, transform.Coordinates)));
        }

        return tiles;
    }

    /// <summary>The centre of a tile: anything placed at a tile's own coordinates sits on the corner of four.</summary>
    public EntityCoordinates CenterOf(KsArenaTile tile)
        => _map.ToCenterCoordinates(tile.Grid, tile.Indices);

    /// <summary>
    ///     The tiles reachable from the map's spawn points, found on first use and kept. <see cref="KsMinigameModifierSystem.ApplyToArena"/>
    ///         asks first, before any modifier has spawned something that could cut a room off.
    /// </summary>
    public IReadOnlyList<KsArenaTile> GetReachableTiles(EntityUid map)
    {
        var cache = EnsureComp<KsModifierArenaTilesComponent>(map);
        cache.Reachable ??= FindReachable(map);
        return cache.Reachable;
    }

    private List<KsArenaTile> FindReachable(EntityUid map)
    {
        var reachable = new List<KsArenaTile>();
        var seen = new HashSet<KsArenaTile>();
        var frontier = new Queue<KsArenaTile>();

        foreach (var spawn in GetSpawnTiles(map))
        {
            if (seen.Add(spawn))
                frontier.Enqueue(spawn);
        }

        // A map without spawn points has no "inside" to start from: every walkable tile counts.
        if (frontier.Count == 0)
        {
            var gridQuery = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
            while (gridQuery.MoveNext(out var gridUid, out var gridComp, out var transform))
            {
                if (transform.MapUid != map)
                    continue;

                foreach (var tileRef in _map.GetAllTiles(gridUid, gridComp))
                {
                    var tile = new KsArenaTile(gridUid, tileRef.GridIndices);
                    if (IsFree(tile))
                        reachable.Add(tile);
                }
            }

            return reachable;
        }

        while (frontier.TryDequeue(out var tile))
        {
            reachable.Add(tile);
            foreach (var offset in Neighbours)
            {
                var next = new KsArenaTile(tile.Grid, tile.Indices + offset);
                if (seen.Add(next) && IsFree(next))
                    frontier.Enqueue(next);
            }
        }

        return reachable;
    }

    /// <summary>
    ///     A floor tile (not space or lattice) with nothing impassable on it. Checked now, not only when the arena was
    ///         mapped out: a blast may have torn the floor, a pod may sit on it.
    /// </summary>
    private bool IsFree(KsArenaTile tile)
    {
        if (!_gridQuery.TryComp(tile.Grid, out var gridComp)
            || !_map.TryGetTileRef(tile.Grid, gridComp, tile.Indices, out var tileRef)
            || tileRef.Tile.IsEmpty
            || _turf.IsSpace(tileRef))
            return false;

        return !_turf.IsTileBlocked(tile.Grid, tile.Indices, CollisionGroup.Impassable, gridComp);
    }
}

/// <summary>One tile of an arena: its grid and indices.</summary>
public readonly record struct KsArenaTile(EntityUid Grid, Vector2i Indices);

/// <summary>On an arena map: the tiles reachable from its spawn points, found once by <see cref="KsModifierArenaTilesSystem"/>.</summary>
[RegisterComponent, Access(typeof(KsModifierArenaTilesSystem))]
public sealed partial class KsModifierArenaTilesComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public List<KsArenaTile>? Reachable;
}
