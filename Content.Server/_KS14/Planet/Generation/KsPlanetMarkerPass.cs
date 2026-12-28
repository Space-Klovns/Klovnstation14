using Content.Shared._KS14.Planet;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Planet.Generation;

/// <summary>
///     Deals out a region's markers: ore in its rock, and what is spawned on its open ground.
/// </summary>
internal sealed class KsPlanetMarkerPass
{
    private readonly KsPlanetSurface _surface;
    private readonly KsPlanetRecipe _recipe;
    private readonly KsPlanetScratch _scratch;

    private const int PlacementTries = 40;

    /// <summary>
    ///     What the markers put on open ground, by chunk.
    /// </summary>
    public readonly Dictionary<Vector2i, List<KsPlanetPlacement>> Placements = new();

    private readonly List<int> _frontier = new();

    public KsPlanetMarkerPass(KsPlanetSurface surface, KsPlanetRecipe recipe, KsPlanetScratch scratch)
    {
        _surface = surface;
        _recipe = recipe;
        _scratch = scratch;
    }

    /// <summary>
    ///     Markers, cell by cell over the region: a hash of the cell decides whether it has a group and where its
    ///         search starts; the group grows from there, inside the cell.
    /// </summary>
    public void PlaceMarkers()
    {
        foreach (var marker in _recipe.Markers)
        {
            var cells = KsPlanetRegion.Size / marker.CellSize;

            for (var cy = 0; cy < cells; cy++)
            {
                for (var cx = 0; cx < cells; cx++)
                {
                    PlaceGroup(marker, new Vector2i(cx, cy), cells);
                }
            }
        }
    }

    /// <summary>
    ///     Puts down one cell's group, if it has one.
    /// </summary>
    private void PlaceGroup(KsPlanetRecipe.Marker marker, Vector2i cellIndex, int cells)
    {
        // The cell in array coordinates, which is what its hash is taken from.
        var cellX = _scratch.Region.X * cells + cellIndex.X;
        var cellY = _scratch.Region.Y * cells + cellIndex.Y;

        if (_surface.Hash01(marker.Salt, cellX, cellY) >= marker.Chance)
            return;

        var random = new Random((int) (_surface.Hash01(marker.Salt + 5000, cellX, cellY) * int.MaxValue));
        var corner = new Vector2i(_scratch.Apron, _scratch.Apron) + cellIndex * marker.CellSize;
        var cell = Box2i.FromDimensions(corner, new Vector2i(marker.CellSize, marker.CellSize));

        if (!TryFindSeed(marker, cell, random, out var seed))
            return;

        var size = random.Next(marker.MinGroup, marker.MaxGroup + 1);
        _frontier.Clear();
        _frontier.Add(seed);

        while (_frontier.Count > 0 && size > 0)
        {
            var pick = random.Next(_frontier.Count);
            var index = _frontier[pick];
            _frontier.RemoveSwap(pick);

            if (!IsCandidate(marker, index))
                continue;

            _scratch.Flags[index] |= KsPlanetTileFlags.Occupied;
            size--;

            if (marker.Prototype is { } prototype)
                AddPlacement(index, prototype);
            else
                _scratch.Entities[index] = marker.Mask[_scratch.Entities[index]];

            AddNeighbours(marker, index, cell);
        }
    }

    private bool TryFindSeed(KsPlanetRecipe.Marker marker, Box2i cell, Random random, out int seed)
    {
        for (var attempt = 0; attempt < PlacementTries; attempt++)
        {
            seed = (cell.Bottom + random.Next(marker.CellSize)) * _scratch.Side + cell.Left + random.Next(marker.CellSize);

            if (IsCandidate(marker, seed))
                return true;
        }

        seed = -1;
        return false;
    }

    /// <summary>
    ///     Lets a group grow on to the tiles around one of its own, inside its cell.
    /// </summary>
    private void AddNeighbours(KsPlanetRecipe.Marker marker, int index, Box2i cell)
    {
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var x = index % _scratch.Side + dx;
                var y = index / _scratch.Side + dy;

                if ((dx == 0 && dy == 0) || x < cell.Left || x >= cell.Right || y < cell.Bottom || y >= cell.Top)
                    continue;

                var neighbour = y * _scratch.Side + x;

                if (!_frontier.Contains(neighbour) && IsCandidate(marker, neighbour))
                    _frontier.Add(neighbour);
            }
        }
    }

    private bool IsCandidate(KsPlanetRecipe.Marker marker, int index)
    {
        if ((_scratch.Flags[index] & (KsPlanetTileFlags.Occupied | KsPlanetTileFlags.Reserved | KsPlanetTileFlags.Outside)) != 0)
            return false;

        if (marker.Prototype == null)
            return marker.Mask.ContainsKey(_scratch.Entities[index]);

        if (_scratch.Entities[index] != KsPlanetScratch.NoEntity ||
            (_scratch.Flags[index] & (KsPlanetTileFlags.Blocking | KsPlanetTileFlags.Barrier)) != 0 ||
            _scratch.BarrierDistance[index] < marker.MinBarrierDistance)
        {
            return false;
        }

        var (px, py) = _scratch.Wrapped(index);
        return _surface.StationDistance(px, py) >= marker.MinStationDistance;
    }

    private void AddPlacement(int index, EntProtoId prototype)
    {
        var (px, py) = _scratch.Wrapped(index);
        var tile = new Vector2i(px, py) + _surface.Origin;
        var chunk = SharedMapSystem.GetChunkIndices(tile, KsPlanetTerrain.ChunkSize);

        if (!Placements.TryGetValue(chunk, out var list))
        {
            list = new List<KsPlanetPlacement>();
            Placements[chunk] = list;
        }

        list.Add(new KsPlanetPlacement(py * _surface.Width + px, tile, prototype));
    }
}
