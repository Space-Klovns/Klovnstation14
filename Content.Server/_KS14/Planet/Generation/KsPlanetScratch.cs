using Content.Shared._KS14.Planet;

namespace Content.Server._KS14.Planet.Generation;

/// <summary>
///     One region being built: the ground of the region and its apron, and what may be done to a tile of it.
/// </summary>
internal sealed class KsPlanetScratch
{
    public const byte NoEntity = 0;

    private static readonly Vector2i[] Directions = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    private readonly KsPlanetSurface _surface;
    private readonly KsPlanetRecipe _recipe;

    public readonly Vector2i Region;

    /// <summary>
    ///     Width of the ground kept around the region, on every side.
    /// </summary>
    public readonly int Apron;

    /// <summary>
    ///     Side of the scratch area: the region and the apron on both sides.
    /// </summary>
    public readonly int Side;

    /// <summary>
    ///     Array coordinates of the scratch area's corner, before wrapping.
    /// </summary>
    private readonly int _left;

    private readonly int _bottom;

    public readonly byte[] Tiles;
    public readonly byte[] Entities;
    public readonly KsPlanetTileFlags[] Flags;
    public readonly byte[] BarrierDistance;

    /// <summary>
    ///     The tile under each <see cref="KsPlanetTileFlags.Liquid"/> tile, which a path cut through the liquid leaves.
    /// </summary>
    public readonly Dictionary<int, byte> UnderLiquid = new();

    public KsPlanetScratch(KsPlanetSurface surface, KsPlanetRecipe recipe, Vector2i region)
    {
        _surface = surface;
        _recipe = recipe;
        Region = region;
        Apron = recipe.Reach + 1;
        Side = KsPlanetRegion.Size + Apron * 2;
        _left = region.X * KsPlanetRegion.Size - Apron;
        _bottom = region.Y * KsPlanetRegion.Size - Apron;

        var count = Side * Side;
        Tiles = new byte[count];
        Entities = new byte[count];
        Flags = new KsPlanetTileFlags[count];
        BarrierDistance = new byte[count];

        if (surface.Wrap)
            return;

        for (var index = 0; index < count; index++)
        {
            var (px, py) = Planet(index % Side, index / Side);

            if (px < 0 || py < 0 || px >= surface.Width || py >= surface.Height)
                Flags[index] = KsPlanetTileFlags.Outside;
        }
    }

    /// <summary>
    ///     A copy of one of the scratch arrays' tiles that belong to the region itself.
    /// </summary>
    public byte[] CopyRegion(byte[] source)
    {
        var copy = new byte[KsPlanetRegion.Size * KsPlanetRegion.Size];

        for (var y = 0; y < KsPlanetRegion.Size; y++)
        {
            Array.Copy(source, (y + Apron) * Side + Apron, copy, y * KsPlanetRegion.Size, KsPlanetRegion.Size);
        }

        return copy;
    }

    /// <summary>
    ///     Array coordinates of a scratch tile, before wrapping.
    /// </summary>
    private (int X, int Y) Planet(int x, int y) => (_left + x, _bottom + y);

    /// <summary>
    ///     Array coordinates of a scratch tile, wrapped onto the planet.
    /// </summary>
    public (int X, int Y) Wrapped(int index)
    {
        var (x, y) = Planet(index % Side, index / Side);

        if (!_surface.Wrap)
            return (x, y);

        return (KsPlanetWrap.Mod(x, _surface.Width), KsPlanetWrap.Mod(y, _surface.Height));
    }

    /// <summary>
    ///     Runs over the square of scratch tiles from <paramref name="from"/> to <paramref name="to"/> on both axes
    ///         that lie on the planet, with their wrapped array coordinates.
    /// </summary>
    public void ForEachInside(int from, int to, Action<int, int, int> action)
    {
        for (var y = from; y < to; y++)
        {
            for (var x = from; x < to; x++)
            {
                var index = y * Side + x;

                if ((Flags[index] & KsPlanetTileFlags.Outside) != 0)
                    continue;

                var (px, py) = Wrapped(index);
                action(index, px, py);
            }
        }
    }

    /// <summary>
    ///     Every scratch tile standing for an array-coordinate tile: one, or more where a small wrapping planet is
    ///         narrower than the scratch area.
    /// </summary>
    public void ForEachLocal(int px, int py, Action<int> action)
    {
        var stepX = _surface.Wrap ? _surface.Width : int.MaxValue;
        var stepY = _surface.Wrap ? _surface.Height : int.MaxValue;
        var startX = _surface.Wrap ? _left + KsPlanetWrap.Mod(px - _left, _surface.Width) : px;
        var startY = _surface.Wrap ? _bottom + KsPlanetWrap.Mod(py - _bottom, _surface.Height) : py;

        for (var y = startY - _bottom; y >= 0 && y < Side; y = stepY == int.MaxValue ? Side : y + stepY)
        {
            for (var x = startX - _left; x >= 0 && x < Side; x = stepX == int.MaxValue ? Side : x + stepX)
            {
                var index = y * Side + x;

                if ((Flags[index] & KsPlanetTileFlags.Outside) == 0)
                    action(index);
            }
        }
    }

    public void SetTile(int index, byte tile)
    {
        Tiles[index] = tile;

        if (_recipe.BarrierTiles.Contains(tile))
            Flags[index] |= KsPlanetTileFlags.Barrier;
        else if ((Flags[index] & KsPlanetTileFlags.Liquid) == 0) // the liquid is a barrier whatever is under it
            Flags[index] &= ~KsPlanetTileFlags.Barrier;
    }

    /// <summary>
    ///     Puts a liquid entity on a tile, over <paramref name="tile"/> if one is given. Flora and mobs keep back from
    ///         it; if it is <paramref name="blocking"/> a path may be cut through it, which leaves <paramref name="under"/>.
    /// </summary>
    public void Flood(int index, byte? tile, byte entity, byte under, bool blocking)
    {
        if (tile is { } liquidTile)
            SetTile(index, liquidTile);

        if (entity == NoEntity)
            return;

        Entities[index] = entity;
        Flags[index] |= KsPlanetTileFlags.Barrier | KsPlanetTileFlags.Liquid;
        UnderLiquid[index] = under;

        if (blocking)
            Flags[index] |= KsPlanetTileFlags.Blocking;
    }

    /// <summary>
    ///     Takes whatever is on a tile off it, and leaves a liquid as the tile under it.
    /// </summary>
    public void Clear(int index, bool reserve)
    {
        Entities[index] = NoEntity;

        if ((Flags[index] & KsPlanetTileFlags.Liquid) != 0 && UnderLiquid.TryGetValue(index, out var under))
            Tiles[index] = under;

        Flags[index] &= ~(KsPlanetTileFlags.Blocking | KsPlanetTileFlags.Liquid | KsPlanetTileFlags.Barrier);

        if (_recipe.BarrierTiles.Contains(Tiles[index]))
            Flags[index] |= KsPlanetTileFlags.Barrier;

        if (reserve)
            Flags[index] |= KsPlanetTileFlags.Reserved;
    }

    /// <summary>
    ///     The neighbour one step in a direction, inside the square from <paramref name="from"/> to
    ///         <paramref name="to"/>, or -1.
    /// </summary>
    public int Step(int index, int dir, int from, int to)
    {
        var x = index % Side + Directions[dir].X;
        var y = index / Side + Directions[dir].Y;
        return x < from || y < from || x >= to || y >= to ? -1 : y * Side + x;
    }

    public void Neighbours(int index, Span<int> neighbours, int from, int to)
    {
        for (var dir = 0; dir < 4; dir++)
        {
            neighbours[dir] = Step(index, dir, from, to);
        }
    }
}
