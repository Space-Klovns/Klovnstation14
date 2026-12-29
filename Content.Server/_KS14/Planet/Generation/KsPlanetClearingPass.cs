using Content.Shared._KS14.Planet;

namespace Content.Server._KS14.Planet.Generation;

/// <summary>
///     Clears a region where it has to be clear: around grids, under ruins, and at its gates.
/// </summary>
internal sealed class KsPlanetClearingPass
{
    private readonly KsPlanetSurface _surface;
    private readonly KsPlanetRecipe _recipe;
    private readonly KsPlanetScratch _scratch;
    private readonly List<Box2i> _ruinBoxes;

    public KsPlanetClearingPass(KsPlanetSurface surface, KsPlanetRecipe recipe, KsPlanetScratch scratch, List<Box2i> ruinBoxes)
    {
        _surface = surface;
        _recipe = recipe;
        _scratch = scratch;
        _ruinBoxes = ruinBoxes;
    }

    /// <summary>
    ///     Clears and keeps clear the ground around every grid, every ruin's footprint, and the gates of this region
    ///         and its neighbours.
    /// </summary>
    public void ClearReserved()
    {
        _scratch.ForEachInside(0, _scratch.Side, (index, px, py) =>
        {
            var reserve = false;

            foreach (var footprint in _surface.Footprints)
            {
                reserve |= _surface.InBox(px, py, footprint.Enlarged(_recipe.StationClearance));
            }

            foreach (var ruin in _ruinBoxes)
            {
                reserve |= _surface.InBox(px, py, ruin);
            }

            if (reserve)
                _scratch.Clear(index, reserve: true);
        });

        if (!_recipe.EnsureConnectivity)
            return;

        // The gates on every edge of this region and of those around it that the apron reaches.
        for (var ry = _scratch.Region.Y - 1; ry <= _scratch.Region.Y + 1; ry++)
        {
            for (var rx = _scratch.Region.X - 1; rx <= _scratch.Region.X + 1; rx++)
            {
                foreach (var gate in GatesOf(rx, ry))
                {
                    _scratch.ForEachLocal(gate.X, gate.Y, index => _scratch.Clear(index, reserve: true));
                }
            }
        }
    }

    /// <summary>
    ///     The gate tiles on the four edges of a region, two tiles wide on each side of each edge, in array
    ///         coordinates. None on an edge that is the edge of a planet that doesn't wrap.
    /// </summary>
    private IEnumerable<Vector2i> GatesOf(int rx, int ry)
    {
        var regionsX = _surface.Width / KsPlanetRegion.Size;
        var regionsY = _surface.Height / KsPlanetRegion.Size;

        if (!_surface.Wrap && (rx < 0 || ry < 0 || rx >= regionsX || ry >= regionsY))
            yield break;

        var wrappedX = KsPlanetWrap.Mod(rx, regionsX);
        var wrappedY = KsPlanetWrap.Mod(ry, regionsY);

        // West and east edges: vertical, at the region's first column and one past its last.
        foreach (var column in new[] { wrappedX, wrappedX + 1 })
        {
            if (!_surface.Wrap && (column == 0 || column == regionsX))
                continue;

            var x = column * KsPlanetRegion.Size;
            var y = wrappedY * KsPlanetRegion.Size + _surface.GateOffset(true, KsPlanetWrap.Mod(column, regionsX), wrappedY);

            for (var dy = 0; dy < 2; dy++)
            {
                yield return new Vector2i(x - 1, y + dy);
                yield return new Vector2i(x, y + dy);
            }
        }

        foreach (var row in new[] { wrappedY, wrappedY + 1 })
        {
            if (!_surface.Wrap && (row == 0 || row == regionsY))
                continue;

            var y = row * KsPlanetRegion.Size;
            var x = wrappedX * KsPlanetRegion.Size + _surface.GateOffset(false, KsPlanetWrap.Mod(row, regionsY), wrappedX);

            for (var dx = 0; dx < 2; dx++)
            {
                yield return new Vector2i(x + dx, y - 1);
                yield return new Vector2i(x + dx, y);
            }
        }
    }
}
