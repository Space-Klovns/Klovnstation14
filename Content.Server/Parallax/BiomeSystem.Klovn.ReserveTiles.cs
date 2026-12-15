using Content.Shared.Parallax.Biomes;
using Robust.Shared.Utility;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.Parallax;

// KS14: partial so a grid loaded onto a planet can reserve its whole area in one tile write.
public sealed partial class BiomeSystem
{
    /// <summary>
    ///     <see cref="ReserveTiles"/> for many tiles at once: marks every index in <paramref name="indices"/> as modified,
    ///         so chunks loaded later skip it, and writes all of them in one <c>SetTiles</c>. A tile that is in
    ///         <paramref name="emptyIndices"/> is emptied; every other gets its biome tile if it has none.
    /// </summary>
    public void KsReserveTiles(EntityUid mapUid, IEnumerable<Vector2i> indices, IReadOnlySet<Vector2i> emptyIndices)
    {
        if (!TryComp<BiomeComponent>(mapUid, out var biome) || !TryComp<MapGridComponent>(mapUid, out var mapGrid))
            return;

        var tiles = new List<(Vector2i Index, Tile Tile)>();
        foreach (var index in indices)
        {
            var chunkOrigin = SharedMapSystem.GetChunkIndices(index, ChunkSize) * ChunkSize;
            biome.ModifiedTiles.GetOrNew(chunkOrigin).Add(index);

            if (emptyIndices.Contains(index))
            {
                tiles.Add((index, Tile.Empty));
                continue;
            }

            if (_mapSystem.TryGetTileRef(mapUid, mapGrid, index, out var existing) && !existing.Tile.IsEmpty)
                continue;

            if (TryGetBiomeTile(index, biome.Layers, biome.Seed, (mapUid, mapGrid), out var tile) && tile is { } biomeTile)
                tiles.Add((index, biomeTile));
        }

        _mapSystem.SetTiles(mapUid, mapGrid, tiles);
    }
}
