using System.Numerics;
using System.Runtime.InteropServices;
using Content.Shared.Atmos;

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionGridTileFlood
{
    /// <summary>
    ///     The explosion in the space around the grid, once it is all worked out. Null if it didn't get to space.
    /// </summary>
    public ExplosionSpaceTileFlood? KsSpaceFlood;

    /// <summary>
    ///     The sides that the explosion got to from elsewhere on the grid, of every tile with something airtight on it,
    ///         whether it got in or not.
    /// </summary>
    private readonly Dictionary<Vector2i, AtmosDirection> _ksReachedSides = new();

    /// <param name="entryDirections">As given to <see cref="ProcessNewTile"/>: invalid when coming from space.</param>
    private void KsAddReachedSides(Vector2i tile, AtmosDirection entryDirections)
    {
        ref var reachedSides = ref CollectionsMarshal.GetValueRefOrAddDefault(_ksReachedSides, tile, out _);
        reachedSides |= entryDirections;
    }

    /// <summary>
    ///     Whether the explosion got to <paramref name="side"/> of <paramref name="tile"/>, or onto the tile itself.
    /// </summary>
    public bool KsReaches(Vector2i tile, AtmosDirection side)
    {
        var front = tile.Offset(side);
        return KsEnters(tile) ||
               _ksReachedSides.GetValueOrDefault(tile).IsFlagSet(side) ||
               // It doesn't go on from its outermost tiles, so those are not among the sides.
               ProcessedTiles.Contains(front) ||
               _spaceTiles.Contains(front) && KsSpaceFlood?.KsTouches(KsGetSpaceTile(front)) == true;
    }

    /// <summary>
    ///     The tile of the explosion in space that the middle of a tile of this grid is on.
    /// </summary>
    private Vector2i KsGetSpaceTile(Vector2i tile)
    {
        return _needToTransform ? Vector2.Transform(tile, _matrix).Floored() : tile;
    }
}
