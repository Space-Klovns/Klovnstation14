using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     What a stripe on a side tile is: a line along one edge, a corner over two neighbouring edges, an end over three,
///         or the small square in one corner.
/// </summary>
public enum KsDressingDecalShape : byte
{
    /// <summary>
    ///     One edge, <see cref="KsCorridorDecal.Direction"/>: North, East, South or West.
    /// </summary>
    Line,

    /// <summary>
    ///     Two neighbouring edges: NorthEast, NorthWest, SouthEast or SouthWest.
    /// </summary>
    Corner,

    /// <summary>
    ///     Three edges, keyed by the middle one; the edge opposite it is open.
    /// </summary>
    End,

    /// <summary>
    ///     The small square in one corner: NorthEast, NorthWest, SouthEast or SouthWest.
    /// </summary>
    InnerCorner,
}

/// <summary>
///     One stripe the planner puts on a side tile, facing the walkway beside it.
/// </summary>
public readonly record struct KsCorridorDecal(Vector2i Tile, KsDressingDecalShape Shape, Direction Direction);

/// <summary>
///     Splits corridor floor into a walkway, one tile wide down the middle of each 3-wide stretch, and side floor, and
///         plans the hazard stripes the side tiles get along the edges they share with the walkway. Pure: tiles in,
///         placements out, so the geometry is tested without a map.
/// </summary>
/// <remarks>
///     A tile is a walkway candidate when all eight of its neighbours are floor: on a 3-wide straight the middle line,
///         through an elbow, a T or a crossing the middle lines meeting, and one tile short of a dead end or a door
///         mouth (the door's flanking walls are not floor). Candidates in a 2x2 block of candidates are dropped, so a
///         corridor 4 or more wide, or open floor where corridors merge, gets no walkway; so are walkway pieces shorter
///         than <c>minLength</c>. Narrower corridors (1 or 2 wide) have no candidates: side floor only.
/// </remarks>
public static class KsCorridorDressingPlanner
{
    private static readonly Direction[] Cardinals = [Direction.North, Direction.East, Direction.South, Direction.West];

    private static readonly Direction[] Diagonals =
        [Direction.NorthEast, Direction.SouthEast, Direction.SouthWest, Direction.NorthWest];

    /// <param name="floor">The corridor tiles to dress.</param>
    /// <param name="minLength">The fewest tiles a connected piece of walkway keeps; shorter pieces are side floor.</param>
    /// <param name="walkway">Cleared, then receives the walkway tiles.</param>
    /// <param name="decals">Cleared, then receives the stripes, in <see cref="KsTileOrder"/> of their tiles.</param>
    public static void Plan(IReadOnlySet<Vector2i> floor, int minLength, HashSet<Vector2i> walkway, List<KsCorridorDecal> decals)
    {
        walkway.Clear();
        decals.Clear();

        var candidates = new HashSet<Vector2i>();
        foreach (var tile in floor)
        {
            if (AllNeighboursIn(floor, tile))
                candidates.Add(tile);
        }

        foreach (var tile in candidates)
        {
            if (!InCandidateBlock(candidates, tile))
                walkway.Add(tile);
        }

        DropShortPieces(walkway, minLength);

        var sides = new List<Vector2i>(floor.Count);
        foreach (var tile in floor)
        {
            if (!walkway.Contains(tile))
                sides.Add(tile);
        }

        sides.Sort(KsTileOrder.Compare);

        foreach (var tile in sides)
        {
            AddStripes(tile, walkway, decals);
        }
    }

    private static bool AllNeighboursIn(IReadOnlySet<Vector2i> floor, Vector2i tile)
    {
        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                if (!floor.Contains(tile + new Vector2i(x, y)))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Whether any of the four 2x2 blocks a tile is part of is all candidates.
    /// </summary>
    private static bool InCandidateBlock(HashSet<Vector2i> candidates, Vector2i tile)
    {
        foreach (var diagonal in Diagonals)
        {
            var offset = diagonal.ToIntVec();

            if (candidates.Contains(tile + offset) &&
                candidates.Contains(tile + new Vector2i(offset.X, 0)) &&
                candidates.Contains(tile + new Vector2i(0, offset.Y)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Removes every 4-connected piece of the walkway with fewer than <paramref name="minLength"/> tiles. Which
    ///         tiles go depends only on the set, never on the order it enumerates in.
    /// </summary>
    private static void DropShortPieces(HashSet<Vector2i> walkway, int minLength)
    {
        if (minLength <= 1)
            return;

        var seen = new HashSet<Vector2i>();
        var piece = new List<Vector2i>();
        var open = new Stack<Vector2i>();
        var drop = new List<Vector2i>();

        foreach (var start in walkway)
        {
            if (!seen.Add(start))
                continue;

            piece.Clear();
            open.Push(start);

            while (open.TryPop(out var tile))
            {
                piece.Add(tile);

                foreach (var side in Cardinals)
                {
                    var neighbour = tile + side.ToIntVec();

                    if (walkway.Contains(neighbour) && seen.Add(neighbour))
                        open.Push(neighbour);
                }
            }

            if (piece.Count < minLength)
                drop.AddRange(piece);
        }

        walkway.ExceptWith(drop);
    }

    /// <summary>
    ///     The stripes of one side tile: one piece over the edges it shares with the walkway, and a small square in
    ///         each corner that only touches the walkway diagonally.
    /// </summary>
    private static void AddStripes(Vector2i tile, HashSet<Vector2i> walkway, List<KsCorridorDecal> decals)
    {
        var edges = new List<Direction>(4);

        foreach (var side in Cardinals)
        {
            if (walkway.Contains(tile + side.ToIntVec()))
                edges.Add(side);
        }

        AddEdgeStripes(tile, edges, decals);

        foreach (var diagonal in Diagonals)
        {
            var offset = diagonal.ToIntVec();

            if (!walkway.Contains(tile + offset))
                continue;

            if (walkway.Contains(tile + new Vector2i(offset.X, 0)) || walkway.Contains(tile + new Vector2i(0, offset.Y)))
                continue;

            decals.Add(new KsCorridorDecal(tile, KsDressingDecalShape.InnerCorner, diagonal));
        }
    }

    /// <summary>
    ///     The piece over a side tile's walkway edges, listed North, East, South, West: a line for one, a corner for
    ///         two neighbouring ones, an end for three; lines on each when they are opposite, or all four.
    /// </summary>
    private static void AddEdgeStripes(Vector2i tile, List<Direction> edges, List<KsCorridorDecal> decals)
    {
        switch (edges.Count)
        {
            case 0:
                return;
            case 2 when edges[0].GetOpposite() != edges[1]:
                decals.Add(new KsCorridorDecal(tile, KsDressingDecalShape.Corner, CornerOf(edges[0], edges[1])));
                return;
            case 3:
                decals.Add(new KsCorridorDecal(tile, KsDressingDecalShape.End, MiddleOf(edges)));
                return;
        }

        foreach (var edge in edges)
        {
            decals.Add(new KsCorridorDecal(tile, KsDressingDecalShape.Line, edge));
        }
    }

    /// <summary>
    ///     The diagonal between two neighbouring cardinal directions.
    /// </summary>
    private static Direction CornerOf(Direction first, Direction second)
    {
        return (first.ToIntVec() + second.ToIntVec()).AsDirection();
    }

    /// <summary>
    ///     Of three cardinal directions, the one whose opposite is missing.
    /// </summary>
    private static Direction MiddleOf(List<Direction> edges)
    {
        foreach (var side in Cardinals)
        {
            if (!edges.Contains(side))
                return side.GetOpposite();
        }

        return edges[0];
    }
}
