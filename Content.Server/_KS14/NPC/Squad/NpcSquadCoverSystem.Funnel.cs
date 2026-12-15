using Robust.Shared.Map.Components;

namespace Content.Server._KS14.NPC.Squad;

public sealed partial class NpcSquadCoverSystem
{
    /// <summary>
    ///     Whether every tile on the straight line from <paramref name="fromTile"/> to <paramref name="toTile"/> is floor
    ///         <paramref name="walkerUid"/> could walk, no more than <paramref name="maxWidth"/> tiles wide across that line
    ///         (the run of floor through it, at right angles to the bearing, doors counted as floor). A funnel: no room to
    ///         step aside from what comes down it. False for a line of one tile.
    /// </summary>
    internal bool IsLaneNarrow(EntityUid walkerUid,
        Entity<MapGridComponent> grid,
        Vector2i fromTile,
        Vector2i toTile,
        int maxWidth)
    {
        return IsLaneNarrow(CreateAnalysis(walkerUid, grid), fromTile, toTile, maxWidth);
    }

    /// <summary>
    ///     As <see cref="IsLaneNarrow(EntityUid, Entity{MapGridComponent}, Vector2i, Vector2i, int)"/>, reusing
    ///         <paramref name="analysis"/>'s tile classification between candidates on its grid.
    /// </summary>
    internal bool IsLaneNarrow(RoomAnalysis analysis,
        Vector2i fromTile,
        Vector2i toTile,
        int maxWidth)
    {
        var delta = toTile - fromTile;
        var steps = Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y));
        if (steps == 0)
            return false;

        var acrossY = Math.Abs(delta.X) >= Math.Abs(delta.Y);
        var across = acrossY ? new Vector2i(0, 1) : new Vector2i(1, 0);

        for (var step = 0; step <= steps; step++)
        {
            var tile = new Vector2i(
                fromTile.X + (int) MathF.Round(delta.X * (float) step / steps),
                fromTile.Y + (int) MathF.Round(delta.Y * (float) step / steps));

            if (!IsFloor(analysis, tile))
                return false;

            var width = 1;
            for (var offset = 1; offset <= maxWidth && IsFloor(analysis, tile + across * offset); offset++)
            {
                width++;
            }

            for (var offset = 1; offset <= maxWidth && IsFloor(analysis, tile - across * offset); offset++)
            {
                width++;
            }

            if (width > maxWidth)
                return false;
        }

        return true;
    }

    private bool IsFloor(RoomAnalysis analysis, Vector2i tile)
    {
        return GetTileKind(analysis, tile) is TileKind.Walkable or TileKind.Door;
    }
}
