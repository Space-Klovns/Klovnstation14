using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Content.Shared._KS14.Atmos.HazeEdges;

namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     How much shows of the haze in a <see cref="KsHazeSplitCell"/>, seen from somewhere. What crept into a wall is hidden from
///         behind the side it came in through, and what is on the solid half of a diagonal wall from behind its slanted face. All
///         other haze shows, also what is in the middle of a filled tile, such as a closed airlock.
/// </summary>
/// <remarks>
///     Any step this makes is on a side of a wall that is out of sight from there: a wall shows the middle of the cell whenever an
///         open tile beside it does so in plain sight, and the solid half of a diagonal wall shows as much along its straight
///         sides as the tile across them does.
/// </remarks>
public sealed class KsHazeCellSight(KsHazeSplitCell cell)
{
    private readonly KsHazeHalfShares[] _halves = new KsHazeHalfShares[KsHazeSplitCell.Tiles * 2];

    /// <summary>
    ///     How much shows of what is behind the slanted face of each tile's diagonal wall. 1 if it has none.
    /// </summary>
    private readonly float[] _slants = new float[KsHazeSplitCell.Tiles];

    private readonly float[] _sides = new float[KsHazeSplitCell.Tiles];
    private readonly float[] _middles = new float[KsHazeSplitCell.Tiles];

    /// <summary>
    ///     A bit for each tile whose wall hides something.
    /// </summary>
    private int _walls;

    /// <param name="sight">Null if nothing is hidden.</param>
    /// <param name="corner">The first of the cell's tiles.</param>
    /// <returns>Whether some haze may show less than usual.</returns>
    public bool Look(KsHazeSight? sight, Vector2i corner)
    {
        Array.Fill(_halves, KsHazeHalfShares.All);
        if (sight is not { } from || !cell.HasHaze)
            return false;

        var hides = false;
        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            _slants[tile] = SlantShare(from, corner, tile);
            hides |= _slants[tile] < 1f;
        }

        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            _sides[tile] = SideShare(from, corner, tile);
            _middles[tile] = MiddleShare(from, corner, tile);
        }

        _walls = 0;
        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            if (IsHidingWall(from, corner, tile))
                _walls |= 1 << tile;
        }

        if (!hides && _walls == 0)
            return false;

        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            _halves[HalfIndex(tile, true)] = Shares(tile, KsHazeSplitCell.Next(tile), _sides[tile]);
            _halves[HalfIndex(tile, false)] = Shares(tile, KsHazeSplitCell.Previous(tile), _sides[KsHazeSplitCell.Previous(tile)]);
        }

        return true;
    }

    /// <summary>
    ///     What shows on half of a tile's quarter of the cell.
    /// </summary>
    /// <param name="towardsNext">Whether it is the half beside the next tile, or the one beside the previous.</param>
    public KsHazeHalfShares Half(int tile, bool towardsNext)
    {
        return _halves[HalfIndex(tile, towardsNext)];
    }

    private static int HalfIndex(int tile, bool towardsNext)
    {
        return tile * 2 + (towardsNext ? 0 : 1);
    }

    /// <param name="other">The tile this half is beside.</param>
    /// <param name="side">How much shows on a wall of what crept over the side between the two.</param>
    private KsHazeHalfShares Shares(int tile, int other, float side)
    {
        if (IsWall(tile))
            return new KsHazeHalfShares(1f, side, _middles[tile]);

        // The half of a diagonal wall beside a side it blocks is the solid one.
        var slant = _slants[tile];
        if (slant >= 1f || !cell.IsBlocked(tile, other))
            return KsHazeHalfShares.All;

        return new KsHazeHalfShares(slant, IsWall(other) ? slant : 1f, IsOpenBehind(tile) ? 1f : slant);
    }

    private bool IsWall(int tile)
    {
        return (_walls >> tile & 1) != 0;
    }

    /// <summary>
    ///     Whether there is anything but walls across the straight sides of a diagonal wall.
    /// </summary>
    private bool IsOpenBehind(int tile)
    {
        var next = KsHazeSplitCell.Next(tile);
        var previous = KsHazeSplitCell.Previous(tile);
        return cell.IsBlocked(tile, next) && !IsWall(next) || cell.IsBlocked(tile, previous) && !IsWall(previous);
    }

    /// <remarks>
    ///     Looks up what is on a tile only if it is seen from behind, as few are.
    /// </remarks>
    private bool IsHidingWall(KsHazeSight from, Vector2i corner, int tile)
    {
        return cell.IsFilled(tile)
               && MathF.Min(_middles[tile], MathF.Min(_sides[tile], _sides[KsHazeSplitCell.Previous(tile)])) < 1f
               && from.BlocksSight(from.Grid, corner + KsHazeSplitCell.Offset(tile));
    }

    private float SlantShare(KsHazeSight from, Vector2i corner, int tile)
    {
        if (SolidCorner(cell.Edges(tile)) is not { } solidCorner)
            return 1f;

        var position = corner + KsHazeSplitCell.Offset(tile);
        var share = from.SlantShare(position, solidCorner);
        return share >= 1f || from.BlocksSight(from.Grid, position) ? share : 1f;
    }

    /// <returns>Where two blocked sides meet, seen from the middle of the tile. Null unless just those two are.</returns>
    private static Vector2? SolidCorner(KsHazeEdges edges)
    {
        return edges switch
        {
            KsHazeEdges.North | KsHazeEdges.East => new Vector2(1f, 1f),
            KsHazeEdges.South | KsHazeEdges.East => new Vector2(1f, -1f),
            KsHazeEdges.South | KsHazeEdges.West => new Vector2(-1f, -1f),
            KsHazeEdges.North | KsHazeEdges.West => new Vector2(-1f, 1f),
            _ => null,
        };
    }

    /// <summary>
    ///     What crept across the side between a tile and the next one, whichever of them is filled.
    /// </summary>
    private float SideShare(KsHazeSight from, Vector2i corner, int tile)
    {
        var next = KsHazeSplitCell.Next(tile);
        return Share(from, corner, tile, next) ?? Share(from, corner, next, tile) ?? 1f;
    }

    /// <summary>
    ///     What crept into a filled tile at the middle of the cell. The haze there may be of any tile, and is on the open ones beside
    ///         this one too, so it shows from the side of any of those. In a corner there are none, only one diagonal to it.
    /// </summary>
    private float MiddleShare(KsHazeSight from, Vector2i corner, int tile)
    {
        var next = Share(from, corner, KsHazeSplitCell.Next(tile), tile);
        var previous = Share(from, corner, KsHazeSplitCell.Previous(tile), tile);
        if (next == null && previous == null)
            return Share(from, corner, KsHazeSplitCell.Opposite(tile), tile) ?? 1f;

        return MathF.Max(next ?? 0f, previous ?? 0f);
    }

    /// <returns>Null if haze can't creep from the one into the other.</returns>
    private float? Share(KsHazeSight from, Vector2i corner, int source, int tile)
    {
        if (cell.IsFilled(source) || !cell.IsFilled(tile))
            return null;

        var share = from.Share(corner + KsHazeSplitCell.Offset(source), corner + KsHazeSplitCell.Offset(tile));
        return IsBehindSlant(source, tile) ? MathF.Min(share, _slants[source]) : share;
    }

    /// <summary>
    ///     Whether a tile is behind the solid corner of the diagonal wall on another, if that has one.
    /// </summary>
    private bool IsBehindSlant(int source, int tile)
    {
        if (tile != KsHazeSplitCell.Opposite(source))
            return cell.IsBlocked(source, tile);

        return cell.IsBlocked(source, KsHazeSplitCell.Next(source)) && cell.IsBlocked(source, KsHazeSplitCell.Previous(source));
    }
}
