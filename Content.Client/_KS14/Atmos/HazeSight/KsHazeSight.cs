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

    /// <summary>
    ///     How much shows of what is behind the slanted face of a diagonal wall.
    /// </summary>
    /// <param name="solidCorner">The corner the wall fills, seen from the middle of the tile: 1 or -1 on both axes.</param>
    public float SlantShare(Vector2i tile, Vector2 solidCorner)
    {
        var middle = tile + new Vector2(0.5f, 0.5f);
        return Ramp(Vector2.Dot(middle - Position, solidCorner) / solidCorner.Length());
    }

    private static float Share(int source, int tile, float position)
    {
        if (source == tile)
            return 1f;

        return Ramp(tile > source ? tile - position : position - source);
    }

    /// <param name="inFront">Tiles in front of the wall.</param>
    private static float Ramp(float inFront)
    {
        return Math.Clamp(inFront / RampTiles, 0f, 1f);
    }
}
