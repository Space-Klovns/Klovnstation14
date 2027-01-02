using Content.Shared._KS14.Planet;

namespace Content.Server._KS14.Planet.Generation;

/// <summary>
///     Lays a region's tiles, its rivers, and the rock and flora on them.
/// </summary>
internal sealed class KsPlanetTerrainPass
{
    private readonly KsPlanetSurface _surface;
    private readonly KsPlanetRecipe _recipe;
    private readonly KsPlanetScratch _scratch;

    public KsPlanetTerrainPass(KsPlanetSurface surface, KsPlanetRecipe recipe, KsPlanetScratch scratch)
    {
        _surface = surface;
        _recipe = recipe;
        _scratch = scratch;
    }

    public void LayTiles()
    {
        _scratch.ForEachInside(0, _scratch.Side, (index, px, py) =>
        {
            var tile = _recipe.BaseTile;

            foreach (var layer in _recipe.TileLayers)
            {
                if (layer.Allowed.Count > 0 && !layer.Allowed.Contains(tile))
                    continue;

                var value = layer.Noise.Sample(px, py);

                if ((layer.Invert ? -value : value) >= layer.Threshold)
                    tile = layer.Tile;
            }

            _scratch.SetTile(index, tile);
        });
    }

    public void LayRivers()
    {
        var cores = new List<int>();

        foreach (var river in _recipe.Rivers)
        {
            cores.Clear();

            _scratch.ForEachInside(0, _scratch.Side, (index, px, py) =>
            {
                if (river.Allowed.Count > 0 && !river.Allowed.Contains(_scratch.Tiles[index]))
                    return;

                var value = river.Noise.Sample(px, py);
                var onBank = value >= river.BankThreshold;
                var onCore = value >= river.CoreThreshold && !river.IsCrossing(px, py);

                if (!onBank && !onCore)
                    return;

                var bank = river.BankTile ?? _scratch.Tiles[index];

                if (onBank)
                    _scratch.SetTile(index, bank);

                if (!onCore)
                    return;

                _scratch.Flood(index, river.CoreTile, river.CoreEntity, bank, blocking: !river.Walkable);

                if (river.CoreEntity != KsPlanetScratch.NoEntity)
                    cores.Add(index);
            });

            if (river.ClearRadius > 0 && river.ClearTiles.Count > 0)
                ClearAroundRiver(river, cores);
        }
    }

    /// <summary>
    ///     Turns the river's clear tiles back to the base tile within its clear radius of its core, the tile under the
    ///         core included, so that a crossing cut through it later isn't one of them either.
    /// </summary>
    private void ClearAroundRiver(KsPlanetRecipe.River river, List<int> cores)
    {
        // Walking steps from the nearest core, for every tile reached so far.
        var steps = new Dictionary<int, int>();
        var frontier = new List<int>();

        foreach (var core in cores)
        {
            steps[core] = 0;
            frontier.Add(core);
        }

        Span<int> neighbours = stackalloc int[4];

        for (var i = 0; i < frontier.Count; i++)
        {
            var index = frontier[i];

            if (river.ClearTiles.Contains(_scratch.Tiles[index]))
                _scratch.SetTile(index, _recipe.BaseTile);

            if (_scratch.UnderLiquid.TryGetValue(index, out var under) && river.ClearTiles.Contains(under))
                _scratch.UnderLiquid[index] = _recipe.BaseTile;

            if (steps[index] == river.ClearRadius)
                continue;

            _scratch.Neighbours(index, neighbours, 0, _scratch.Side);

            foreach (var neighbour in neighbours)
            {
                if (neighbour < 0 || steps.ContainsKey(neighbour))
                    continue;

                steps[neighbour] = steps[index] + 1;
                frontier.Add(neighbour);
            }
        }
    }

    /// <summary>
    ///     Entities from the layers that are barriers (rock) over the whole scratch area, or the rest (flora) over the
    ///         region alone, since those depend on the distance to barriers.
    /// </summary>
    public void LayEntities(bool barrier)
    {
        var from = barrier ? 0 : _scratch.Apron;
        var to = barrier ? _scratch.Side : _scratch.Apron + KsPlanetRegion.Size;

        foreach (var layer in _recipe.EntityLayers)
        {
            if (layer.Barrier != barrier)
                continue;

            _scratch.ForEachInside(from, to, (index, px, py) =>
            {
                if (_scratch.Entities[index] != KsPlanetScratch.NoEntity ||
                    (_scratch.Flags[index] & KsPlanetTileFlags.Reserved) != 0 ||
                    layer.Allowed.Count > 0 && !layer.Allowed.Contains(_scratch.Tiles[index]))
                {
                    return;
                }

                var value = layer.Noise.Sample(px, py);

                if (layer.Invert)
                    value = -value;

                if (value < layer.Threshold)
                    return;

                var chance = layer.Density;

                if (layer.EdgeFalloff > 0f)
                    chance *= Math.Clamp((value - layer.Threshold) / layer.EdgeFalloff, 0f, 1f);

                if (layer.MinBarrierDistance > 0 || layer.BarrierFalloff > 0)
                {
                    var distance = _scratch.BarrierDistance[index] - layer.MinBarrierDistance;

                    if (distance < 0)
                        return;

                    if (layer.BarrierFalloff > 0)
                        chance *= Math.Min(1f, (distance + 1f) / (layer.BarrierFalloff + 1f));
                }

                if (chance < 1f && _surface.Hash01(layer.Salt, px, py) >= chance)
                    return;

                _scratch.Entities[index] = layer.Entities.Length == 1
                    ? layer.Entities[0]
                    : layer.Entities[(int) (_surface.Hash01(layer.Salt + 1000, px, py) * layer.Entities.Length)];

                if (barrier)
                    _scratch.Flags[index] |= layer.Walkable ? KsPlanetTileFlags.Barrier : KsPlanetTileFlags.Blocking | KsPlanetTileFlags.Barrier;
            });
        }
    }

    /// <summary>
    ///     Works out how far every tile is from the nearest barrier, which the flora and markers go by.
    /// </summary>
    public void MeasureBarrierDistance()
    {
        Array.Fill(_scratch.BarrierDistance, byte.MaxValue);
        var frontier = new List<int>();

        for (var i = 0; i < _scratch.Flags.Length; i++)
        {
            if ((_scratch.Flags[i] & KsPlanetTileFlags.Barrier) == 0)
                continue;

            _scratch.BarrierDistance[i] = 0;
            frontier.Add(i);
        }

        Span<int> neighbours = stackalloc int[4];

        for (var i = 0; i < frontier.Count; i++)
        {
            var index = frontier[i];
            var distance = _scratch.BarrierDistance[index];

            if (distance >= _scratch.Apron)
                continue;

            _scratch.Neighbours(index, neighbours, 0, _scratch.Side);

            foreach (var neighbour in neighbours)
            {
                if (neighbour < 0 || _scratch.BarrierDistance[neighbour] <= distance + 1)
                    continue;

                _scratch.BarrierDistance[neighbour] = (byte) (distance + 1);
                frontier.Add(neighbour);
            }
        }
    }
}
