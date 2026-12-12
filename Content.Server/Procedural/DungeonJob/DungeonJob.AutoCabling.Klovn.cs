using Content.Server._KS14.Procedural;

namespace Content.Server.Procedural.DungeonJob;

public sealed partial class DungeonJob
{
    /// <summary>The wall distance from which a tile costs nothing extra to lay cable on.</summary>
    private const int KsCentredWallDistance = 3;

    private const float KsCentringCostPerStep = 0.1f;

    /// <summary>
    ///     How many steps each of <paramref name="tiles"/> is from the nearest wall or from outside the set (a wall
    ///         is 0). Computed once for a whole cabling pass.
    /// </summary>
    private Dictionary<Vector2i, int> GetKsWallDistances(HashSet<Vector2i> tiles)
    {
        return KsWallDistances.Compute(tiles, tiles.Contains, HasWall);
    }

    private static float GetKsCentringCost(Dictionary<Vector2i, int>? wallDistances, Vector2i tile)
    {
        if (wallDistances == null || !wallDistances.TryGetValue(tile, out var distance))
            return 0f;

        return Math.Max(0, KsCentredWallDistance - distance) * KsCentringCostPerStep;
    }
}
