using System.Runtime.InteropServices;
using Content.Shared.Atmos;
using static Content.Server.Explosion.EntitySystems.ExplosionSystem;

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionGridTileFlood
{
    /// <summary>
    ///     The sides that the explosion got to of every tile with something airtight on it, whether it got in or not.
    /// </summary>
    private readonly Dictionary<Vector2i, AtmosDirection> _ksReachedSides = new();

    /// <param name="entryDirections">As given to <see cref="ProcessNewTile"/>: invalid when coming from space.</param>
    private void KsAddReachedSides(Vector2i tile, AtmosDirection entryDirections)
    {
        if (entryDirections == AtmosDirection.Invalid && _edgeTiles.TryGetValue(tile, out var spaceNeighbors))
        {
            for (var i = 0; i < Atmospherics.Directions; i++)
            {
                var direction = (AtmosDirection)(1 << i);
                if (AnyNeighborBlocked(spaceNeighbors, direction))
                    entryDirections |= direction;
            }
        }

        ref var reachedSides = ref CollectionsMarshal.GetValueRefOrAddDefault(_ksReachedSides, tile, out _);
        reachedSides |= entryDirections;
    }

    /// <summary>
    ///     Whether the explosion got to <paramref name="side"/> of <paramref name="tile"/>, or onto the tile itself.
    /// </summary>
    public bool KsReaches(Vector2i tile, AtmosDirection side)
    {
        return ProcessedTiles.Contains(tile) ||
               EnteredBlockedTiles.Contains(tile) ||
               _ksReachedSides.GetValueOrDefault(tile).IsFlagSet(side);
    }
}
