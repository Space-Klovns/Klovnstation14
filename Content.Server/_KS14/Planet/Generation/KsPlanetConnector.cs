using Content.Shared._KS14.Planet;

namespace Content.Server._KS14.Planet.Generation;

/// <summary>
///     Joins all of a region's open ground to its gates.
/// </summary>
internal sealed class KsPlanetConnector
{
    private readonly KsPlanetRecipe _recipe;
    private readonly KsPlanetScratch _scratch;

    /// <summary>
    ///     How many blocking tiles there are on the way from the root to each tile.
    /// </summary>
    private readonly ushort[] _cost;

    /// <summary>
    ///     The direction each tile was reached in on that way.
    /// </summary>
    private readonly byte[] _parent;

    // The region's own tiles.
    private readonly int _from;
    private readonly int _to;

    private List<int> _current = new();
    private List<int> _next = new();
    private readonly List<int> _area = new();

    public KsPlanetConnector(KsPlanetRecipe recipe, KsPlanetScratch scratch)
    {
        _recipe = recipe;
        _scratch = scratch;
        _cost = new ushort[scratch.Side * scratch.Side];
        _parent = new byte[scratch.Side * scratch.Side];
        _from = scratch.Apron;
        _to = scratch.Apron + KsPlanetRegion.Size;
    }

    /// <summary>
    ///     Joins every open area of the region to one root, by clearing the path through the fewest blocking tiles:
    ///         every area big enough, every area holding a gate or a clearing, and every area running on past the
    ///         region's edge. All of a region's gates are then joined, and so are all the regions. Only the region's
    ///         own tiles are searched and cut.
    /// </summary>
    public void Connect()
    {
        Array.Fill(_cost, ushort.MaxValue);

        var root = FindRoot();
        _cost[root] = 0;
        _current.Add(root);
        MeasureCosts();
        JoinAreas();

        for (var i = 0; i < _scratch.Flags.Length; i++)
        {
            _scratch.Flags[i] &= ~KsPlanetTileFlags.Visited;
        }
    }

    /// <summary>
    ///     The first gate or clearing. One root, not all of them, or the region could end up as several groups each
    ///         joined to its own.
    /// </summary>
    private int FindRoot()
    {
        for (var y = _from; y < _to; y++)
        {
            for (var x = _from; x < _to; x++)
            {
                var index = y * _scratch.Side + x;

                if ((_scratch.Flags[index] & (KsPlanetTileFlags.Reserved | KsPlanetTileFlags.Blocking | KsPlanetTileFlags.Outside)) == KsPlanetTileFlags.Reserved)
                    return index;
            }
        }

        // A region with neither, on a planet of one region that doesn't wrap, is joined from its middle.
        var middle = (_from + KsPlanetRegion.Size / 2) * _scratch.Side + _from + KsPlanetRegion.Size / 2;
        _scratch.Clear(middle, reserve: false);
        return middle;
    }

    /// <summary>
    ///     Finds the way from the root to every tile that goes through the fewest blocking ones, a level of cost at a time.
    /// </summary>
    private void MeasureCosts()
    {
        Span<int> neighbours = stackalloc int[4];
        var level = 0;

        while (_current.Count > 0)
        {
            for (var i = 0; i < _current.Count; i++)
            {
                var index = _current[i];

                if (_cost[index] != level)
                    continue;

                _scratch.Neighbours(index, neighbours, _from, _to);

                for (var dir = 0; dir < 4; dir++)
                {
                    var neighbour = neighbours[dir];

                    if (neighbour < 0 || (_scratch.Flags[neighbour] & KsPlanetTileFlags.Outside) != 0)
                        continue;

                    var step = (_scratch.Flags[neighbour] & KsPlanetTileFlags.Blocking) != 0 ? 1 : 0;
                    var newCost = level + step;

                    if (newCost >= _cost[neighbour] || newCost >= ushort.MaxValue)
                        continue;

                    _cost[neighbour] = (ushort) newCost;
                    _parent[neighbour] = (byte) dir;
                    (step == 0 ? _current : _next).Add(neighbour);
                }
            }

            _current.Clear();
            (_current, _next) = (_next, _current);
            level++;
        }
    }

    /// <summary>
    ///     Joins every open area that the root can't be reached from, unless it is too small to matter.
    /// </summary>
    private void JoinAreas()
    {
        for (var y = _from; y < _to; y++)
        {
            for (var x = _from; x < _to; x++)
            {
                var start = y * _scratch.Side + x;

                // Every open tile still at a cost belongs to an area the gates can't reach.
                if (_cost[start] == 0 ||
                    _cost[start] == ushort.MaxValue ||
                    (_scratch.Flags[start] & (KsPlanetTileFlags.Blocking | KsPlanetTileFlags.Visited | KsPlanetTileFlags.Outside)) != 0)
                {
                    continue;
                }

                GatherArea(start, out var cheapest, out var mustJoin);

                if (_area.Count >= _recipe.MinRegionSize || mustJoin)
                    CutPath(cheapest);
            }
        }
    }

    /// <summary>
    ///     Gathers the open area a tile is in.
    /// </summary>
    /// <param name="cheapest">The tile of it that is joined to the root through the fewest blocking tiles.</param>
    /// <param name="mustJoin">Whether it is to be joined whatever its size.</param>
    private void GatherArea(int start, out int cheapest, out bool mustJoin)
    {
        Span<int> neighbours = stackalloc int[4];
        _area.Clear();
        _area.Add(start);
        _scratch.Flags[start] |= KsPlanetTileFlags.Visited;
        cheapest = start;
        mustJoin = false;

        for (var i = 0; i < _area.Count; i++)
        {
            var index = _area[i];

            if (_cost[index] < _cost[cheapest])
                cheapest = index;

            // An area running on past the region's edge may be big enough with the rest of it, which
            //      this region can't see; one holding a gate or a clearing must be joined whatever its size.
            var x2 = index % _scratch.Side;
            var y2 = index / _scratch.Side;
            mustJoin |= x2 == _from || y2 == _from || x2 == _to - 1 || y2 == _to - 1 ||
                        (_scratch.Flags[index] & KsPlanetTileFlags.Reserved) != 0;

            _scratch.Neighbours(index, neighbours, _from, _to);

            foreach (var neighbour in neighbours)
            {
                if (neighbour < 0 ||
                    (_scratch.Flags[neighbour] & (KsPlanetTileFlags.Blocking | KsPlanetTileFlags.Visited | KsPlanetTileFlags.Outside)) != 0)
                {
                    continue;
                }

                _scratch.Flags[neighbour] |= KsPlanetTileFlags.Visited;
                _area.Add(neighbour);
            }
        }
    }

    /// <summary>
    ///     Walks back to the root, clearing whatever blocks the way.
    /// </summary>
    private void CutPath(int walk)
    {
        while (_cost[walk] != 0)
        {
            if ((_scratch.Flags[walk] & KsPlanetTileFlags.Blocking) != 0)
                _scratch.Clear(walk, reserve: false);

            walk = _scratch.Step(walk, _parent[walk] ^ 1, _from, _to);
        }
    }
}
