using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._KS14.Tiles;

/// <summary>
///     Picks the grid a tile is built on where grids stand on a map that is a grid itself, as stations and ruins do on a
///         planet. A hole broken in such a grid shows the map's ground, and clicks there land on the map, so without
///         this a rod or tile laid in it would go on the ground instead of sealing the grid.
/// </summary>
public sealed partial class KsBuildGridSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityQuery<MapComponent> _mapQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    ///     How far, in the map's tiles, around the point grids are looked for. A tile beside the one under the point is
    ///         at most a tile away wherever in it the point sits, on a grid turned against the map too; the rest is a
    ///         margin, as a box that only touches a grid's edge may not count as meeting it.
    /// </summary>
    private const float NeighbourReach = 1.5f;

    private static readonly Vector2i[] Cardinals =
    {
        new(1, 0),
        new(-1, 0),
        new(0, 1),
        new(0, -1),
    };

    private List<Entity<MapGridComponent>> _grids = new();

    /// <summary>
    ///     Coordinates on a map's own grid, moved onto the grid standing there that the tile belongs to: the one with a
    ///         tile there, or else the one with the most tiles beside it, as a hole in it or a tile built out from its
    ///         edge. Anything else, or ground nothing stands beside, comes back as it is. Pass the click as it is, not
    ///         aligned to the map's tiles, as the grid's tiles need not line up with the map's.
    /// </summary>
    public EntityCoordinates PreferAttachedGrid(EntityCoordinates coords)
    {
        if (!_mapQuery.HasComp(coords.EntityId) || !_gridQuery.TryComp(coords.EntityId, out var mapGrid))
            return coords;

        var mapCoords = _transform.ToMapCoordinates(coords);
        _grids.Clear();
        _map.FindGridsIntersecting(mapCoords.MapId,
            Box2.CenteredAround(mapCoords.Position, new Vector2(2f * NeighbourReach * mapGrid.TileSize)),
            ref _grids,
            includeMap: false);

        Entity<MapGridComponent>? best = null;
        var bestScore = 0;

        foreach (var grid in _grids)
        {
            var indices = _map.WorldToTile(grid, grid.Comp, mapCoords.Position);
            var score = 0;

            // A tile of its own outranks any number beside it.
            if (_map.TryGetTileRef(grid, grid.Comp, indices, out var tile) && !tile.Tile.IsEmpty)
            {
                score = Cardinals.Length + 1;
            }
            else
            {
                foreach (var step in Cardinals)
                {
                    if (_map.TryGetTileRef(grid, grid.Comp, indices + step, out var beside) && !beside.Tile.IsEmpty)
                        score++;
                }
            }

            // The query's order can differ between client and server, so a tie goes the same way on both.
            if (score < bestScore ||
                score == 0 ||
                score == bestScore && best is { } held && GetNetEntity(grid).Id >= GetNetEntity(held).Id)
            {
                continue;
            }

            best = grid;
            bestScore = score;
        }

        // The same point, only on the grid, so where in the tile it was clicked still counts.
        return best is { } chosen
            ? new EntityCoordinates(chosen, _map.WorldToLocal(chosen, chosen.Comp, mapCoords.Position))
            : coords;
    }
}
