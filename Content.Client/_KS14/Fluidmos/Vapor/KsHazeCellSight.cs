using Content.Client._KS14.Atmos.HazeSight;
using Content.Shared._KS14.Atmos.HazeEdges;

namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     How much shows of the haze in a <see cref="KsHazeSplitCell"/>, seen from somewhere. On a tile that is open to sight, all of it does. On one
///         with something airtight that blocks sight, such as a wall, it shows as far as an open tile it can have come from is
///         in sight. The haze of such a tile itself, as on the open half of a diagonal wall, shows as far as that tile is, but no more
///         than there is of it: what is thicker beside it is from behind.
/// </summary>
/// <remarks>
///     Where tiles meet, that is any of them, hazy or not. So all of them agree there, and haze ends in a step only next to a tile that is
///         itself out of sight.
/// </remarks>
public sealed class KsHazeCellSight(KsHazeSplitCell cell)
{
    private readonly bool[] _blocked = new bool[KsHazeSplitCell.Tiles];

    /// <summary>
    ///     How much is in sight of each tile haze can have come from. 0 for any other.
    /// </summary>
    private readonly float[] _sources = new float[KsHazeSplitCell.Tiles];

    private bool _hides;

    /// <param name="sight">Null if nothing is hidden.</param>
    /// <param name="corner">The first of the cell's tiles.</param>
    /// <returns>Whether some haze may show less than usual.</returns>
    public bool Look(KsHazeSight? sight, Vector2i corner)
    {
        _hides = false;
        if (sight == null || !cell.HasHaze || !FindBlocked(sight, corner))
            return false;

        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            _sources[tile] = 0f;
            if (!IsSource(tile))
                continue;

            _sources[tile] = sight.Share(corner + KsHazeSplitCell.Offset(tile));
            _hides |= _sources[tile] < 1f;
        }

        return _hides;
    }

    /// <summary>
    ///     What shows on a tile's quarter of the cell, since the last <see cref="Look"/>. The cell must be blended.
    /// </summary>
    public KsHazeQuarterShares Quarter(int tile)
    {
        if (!_hides || !_blocked[tile])
            return KsHazeQuarterShares.All;

        return new KsHazeQuarterShares(
            // What is in a closed airlock is its own, and shows from both sides.
            cell.IsFilled(tile) ? 1f : _sources[tile],
            SideShare(tile),
            SideShare(KsHazeSplitCell.Previous(tile)),
            MiddleShare());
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

    /// <summary>
    ///     What shows halfway between a tile and the next one.
    /// </summary>
    private float SideShare(int tile)
    {
        var other = KsHazeSplitCell.Next(tile);
        // Two closed airlocks beside each other: nothing got there from anywhere else.
        if (cell.IsFilled(tile) && cell.IsFilled(other) && _blocked[tile] && _blocked[other])
            return 1f;

        var thickness = cell.Side(tile).W;
        return MathF.Max(ShareFrom(tile, thickness), ShareFrom(other, thickness));
    }

    private float MiddleShare()
    {
        var share = 0f;
        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            share = MathF.Max(share, ShareFrom(tile, cell.Middle.W));
        }

        return share;
    }

    /// <summary>
    ///     How much of the haze where tiles meet shows because one of them is in sight.
    /// </summary>
    /// <param name="thickness">Of the haze there.</param>
    private float ShareFrom(int tile, float thickness)
    {
        var own = cell.Haze(tile).W;
        return _blocked[tile] && own < thickness ? _sources[tile] * own / thickness : _sources[tile];
    }

    /// <summary>
    ///     Whether haze on the tiles around can be from this one. A diagonal wall may be clean, with haze only on what is behind it.
    /// </summary>
    private bool IsSource(int tile)
    {
        return !_blocked[tile] || !cell.IsFilled(tile) && cell.Haze(tile).W > 0f;
    }
}
