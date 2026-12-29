using System.Numerics;
using Robust.Shared.Map.Components;

namespace Content.Client._KS14.Atmos.HazeSight;

/// <summary>
///     Where a grid is looked at from while field of view hides what is behind its walls, and which of its tiles block sight.
/// </summary>
/// <param name="Position">In the grid's tiles.</param>
/// <param name="BlocksSight">Whether a tile of the grid does.</param>
public readonly record struct KsHazeSight(Vector2 Position, Entity<MapGridComponent> Grid, Func<Entity<MapGridComponent>, Vector2i, bool> BlocksSight)
{
    /// <summary>
    ///     Tiles in front of a wall by which all that is on that side of it shows, so that stepping past it is no jump.
    /// </summary>
    private const float RampTiles = 0.25f;

    /// <summary>
    ///     How much shows of what came into a tile from another, from 0 to 1: nothing from behind the side it came in through.
    /// </summary>
    /// <param name="source">Beside the tile or diagonal to it. Then it is about both sides that meet at the corner.</param>
    public float Share(Vector2i source, Vector2i tile)
    {
        return MathF.Min(Share(source.X, tile.X, Position.X), Share(source.Y, tile.Y, Position.Y));
    }

    private static float Share(int source, int tile, float position)
    {
        if (source == tile)
            return 1f;

        var inFront = tile > source ? tile - position : position - source;
        return Math.Clamp(inFront / RampTiles, 0f, 1f);
    }
}
