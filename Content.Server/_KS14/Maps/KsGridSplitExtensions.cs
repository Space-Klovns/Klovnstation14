using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Maps;

/// <summary>
///     Finds the tiles of a grid that split off another on the grid they came from.
/// </summary>
public static class KsGridSplitExtensions
{
    /// <summary>
    ///     What to add to the indices of a tile of <paramref name="newGrid"/> to get those it had on <paramref name="oldGrid"/>.
    ///         A split numbers a piece's tiles afresh, around the middle of the piece.
    /// </summary>
    /// <remarks>
    ///     Only while the split's events are being handled: after that, the grids drift apart.
    /// </remarks>
    public static Vector2i KsGetSplitTileOffset(this SharedMapSystem mapSystem, Entity<MapGridComponent> oldGrid, Entity<MapGridComponent> newGrid)
    {
        // One offset does for every tile, as the two are still turned the same way.
        return mapSystem.LocalToTile(oldGrid.Owner, oldGrid.Comp, new EntityCoordinates(newGrid.Owner, newGrid.Comp.TileSizeHalfVector));
    }
}
