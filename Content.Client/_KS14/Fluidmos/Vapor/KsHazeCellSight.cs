using Content.Client._KS14.Atmos.HazeSight;

namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     How much shows of the haze that crept into the walls of a <see cref="KsHazeSplitCell"/>, seen from somewhere. Haze on
///         open tiles, and in the middle of filled ones such as closed airlocks, always shows.
/// </summary>
/// <remarks>
///     Walls next to each other agree on the middle of the cell, and the two cells on both sides of a wall's middle look at the
///         same tile beside it, so there is no step on a wall or between two.
/// </remarks>
public sealed class KsHazeCellSight
{
    private readonly float[] _sides = new float[KsHazeSplitCell.Tiles];

    /// <summary>
    ///     A bit for each tile that blocks sight.
    /// </summary>
    private int _blocking;

    private float _middle;

    /// <param name="sight">Null if nothing is hidden.</param>
    /// <param name="corner">The first of the cell's tiles.</param>
    /// <returns>Whether some haze may show less than usual.</returns>
    public bool Look(KsHazeSight? sight, Vector2i corner, KsHazeSplitCell cell)
    {
        _blocking = 0;
        if (sight is not { } from || !cell.HasFilled || !IsBehindAny(from, corner, cell))
            return false;

        _middle = 1f;
        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            var position = corner + KsHazeSplitCell.Offset(tile);
            if (!cell.IsFilled(tile) || !from.BlocksSight(from.Grid, position))
                continue;

            _blocking |= 1 << tile;
            _middle = MathF.Min(_middle, MiddleShare(from, corner, cell, tile));
        }

        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            _sides[tile] = SideShare(from, corner, cell, tile);
        }

        return _blocking != 0;
    }

    /// <summary>
    ///     How much of the haze in the middle of the cell shows on a tile.
    /// </summary>
    public float Middle(int tile)
    {
        return IsBlocking(tile) ? _middle : 1f;
    }

    /// <summary>
    ///     How much of the haze halfway between a tile and the next one shows on one of them.
    /// </summary>
    /// <param name="side">The first of the two.</param>
    /// <param name="tile">The one it is drawn on.</param>
    public float Side(int side, int tile)
    {
        return IsBlocking(tile) ? _sides[side] : 1f;
    }

    private bool IsBlocking(int tile)
    {
        return (_blocking >> tile & 1) != 0;
    }

    /// <summary>
    ///     Whether any filled tile is seen from behind, before anything is looked up to see what is on it.
    /// </summary>
    private static bool IsBehindAny(KsHazeSight from, Vector2i corner, KsHazeSplitCell cell)
    {
        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            if (SideShare(from, corner, cell, tile) < 1f || cell.IsFilled(tile) && MiddleShare(from, corner, cell, tile) < 1f)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     What crept across the side between a tile and the next one, whichever of them is filled.
    /// </summary>
    private static float SideShare(KsHazeSight from, Vector2i corner, KsHazeSplitCell cell, int tile)
    {
        var next = KsHazeSplitCell.Next(tile);
        return Share(from, corner, cell, tile, next) ?? Share(from, corner, cell, next, tile) ?? 1f;
    }

    /// <summary>
    ///     The most that shows of any tile's haze that crept into this one.
    /// </summary>
    private static float MiddleShare(KsHazeSight from, Vector2i corner, KsHazeSplitCell cell, int tile)
    {
        float? most = null;
        for (var source = 0; source < KsHazeSplitCell.Tiles; source++)
        {
            if (Share(from, corner, cell, source, tile) is { } share)
                most = MathF.Max(most ?? 0f, share);
        }

        return most ?? 1f;
    }

    /// <returns>Null if no haze creeps from the one into the other.</returns>
    private static float? Share(KsHazeSight from, Vector2i corner, KsHazeSplitCell cell, int source, int tile)
    {
        if (cell.IsFilled(source) || !cell.IsFilled(tile) || cell.Haze(source).W <= 0f)
            return null;

        return from.Share(corner + KsHazeSplitCell.Offset(source), corner + KsHazeSplitCell.Offset(tile));
    }
}
