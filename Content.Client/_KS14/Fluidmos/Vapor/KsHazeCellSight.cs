using Content.Client._KS14.Atmos.HazeSight;
using Content.Shared._KS14.Atmos.HazeEdges;

namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     How much shows of the haze in a <see cref="KsHazeSplitCell"/>, seen from somewhere. On a tile that is open to sight, all of it does. On one
///         with something airtight that blocks sight, such as a wall, it shows as far as an open tile it can have come from is
///         in sight.
/// </summary>
/// <remarks>
///     Where tiles meet, that is any of them, hazy or not. So all of them agree there, and haze ends in a step only next to a tile that is
///         itself out of sight.
/// </remarks>
public sealed class KsHazeCellSight(KsHazeSplitCell cell)
{
    private readonly KsHazeQuarterShares[] _quarters = new KsHazeQuarterShares[KsHazeSplitCell.Tiles];
    private readonly bool[] _blocked = new bool[KsHazeSplitCell.Tiles];

    /// <summary>
    ///     How much is in sight of each tile haze can have come from. 0 for any other.
    /// </summary>
    private readonly float[] _sources = new float[KsHazeSplitCell.Tiles];

    /// <param name="sight">Null if nothing is hidden.</param>
    /// <param name="corner">The first of the cell's tiles.</param>
    /// <returns>Whether some haze may show less than usual.</returns>
    public bool Look(KsHazeSight? sight, Vector2i corner)
    {
        Array.Fill(_quarters, KsHazeQuarterShares.All);
        if (sight == null || !cell.HasHaze || !FindBlocked(sight, corner))
            return false;

        var least = 1f;
        var middle = 0f;
        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            _sources[tile] = 0f;
            if (!IsSource(tile))
                continue;

            _sources[tile] = sight.Share(corner + KsHazeSplitCell.Offset(tile));
            least = MathF.Min(least, _sources[tile]);
            middle = MathF.Max(middle, _sources[tile]);
        }

        if (least >= 1f)
            return false;

        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            if (!_blocked[tile])
                continue;

            _quarters[tile] = new KsHazeQuarterShares(
                // What is in a closed airlock is its own, and shows from both sides.
                cell.IsFilled(tile) ? 1f : _sources[tile],
                SideShare(tile, KsHazeSplitCell.Next(tile)),
                SideShare(tile, KsHazeSplitCell.Previous(tile)),
                middle);
        }

        return true;
    }

    /// <summary>
    ///     What shows on a tile's quarter of the cell.
    /// </summary>
    public KsHazeQuarterShares Quarter(int tile)
    {
        return _quarters[tile];
    }

    /// <summary>
    ///     Finds the tiles with something airtight that blocks sight.
    /// </summary>
    /// <returns>Whether there are any.</returns>
    private bool FindBlocked(KsHazeSight sight, Vector2i corner)
    {
        var any = false;
        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            _blocked[tile] = cell.Edges(tile) != KsHazeEdges.None && sight.IsBlocked(corner + KsHazeSplitCell.Offset(tile));
            any |= _blocked[tile];
        }

        return any;
    }

    private float SideShare(int tile, int other)
    {
        // Two closed airlocks beside each other: nothing got there from anywhere else.
        if (cell.IsFilled(tile) && cell.IsFilled(other) && _blocked[other])
            return 1f;

        return MathF.Max(_sources[tile], _sources[other]);
    }

    /// <summary>
    ///     Whether haze on the tiles around can be from this one. A diagonal wall may be clean, with haze only on what is behind it.
    /// </summary>
    private bool IsSource(int tile)
    {
        return !_blocked[tile] || !cell.IsFilled(tile) && cell.Haze(tile).W > 0f;
    }
}
