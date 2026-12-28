using Content.Shared._KS14.Planet;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Planet;

/// <summary>
///     One generated region of a planet: <see cref="Size"/> x <see cref="Size"/> tiles, one byte each for the tile and the
///         entity on it, as indices into the planet's palettes. 32 KB, and rebuilt exactly whenever it is wanted again.
/// </summary>
public sealed class KsPlanetRegion
{
    public const int Size = 128;

    public readonly Vector2i Index;
    public readonly byte[] Tiles;
    public readonly byte[] Entities;

    /// <summary>
    ///     One-off spawns (mobs, geysers) by the world chunk they are in.
    /// </summary>
    public readonly Dictionary<Vector2i, List<KsPlanetPlacement>> Placements;

    public KsPlanetRegion(Vector2i index, byte[] tiles, byte[] entities, Dictionary<Vector2i, List<KsPlanetPlacement>> placements)
    {
        Index = index;
        Tiles = tiles;
        Entities = entities;
        Placements = placements;
    }
}

/// <summary>
///     A planet's terrain, held region by region as players come near and dropped again once they leave. The planet's
///         shape and palettes are fixed when it is made; regions come and go.
/// </summary>
/// <remarks>
///     Array coordinates run from (0, 0) at <see cref="Origin"/>, the planet's south-west corner. Only touched on the
///         main thread; regions are built on workers and handed over complete.
/// </remarks>
public sealed class KsPlanetTerrain
{
    /// <summary>
    ///     Side of a streaming chunk in tiles. Matches grid chunks, so a streamed chunk is one SetTiles.
    /// </summary>
    public const int ChunkSize = 16;

    /// <summary>
    ///     The tile value of the planet's base tile, which is always resolved first.
    /// </summary>
    public const byte BaseTileIndex = 0;

    public readonly int Width;
    public readonly int Height;
    public readonly bool Wrap;
    public readonly Vector2i Origin;

    /// <summary>
    ///     Tile type ids, by tile value.
    /// </summary>
    public readonly int[] TilePalette;

    /// <summary>
    ///     Entity prototypes, by entity value. Entry 0 is null: no entity.
    /// </summary>
    public readonly EntProtoId?[] EntityPalette;

    public readonly List<KsPlanetRuinPlacement> Ruins;

    public readonly Dictionary<Vector2i, KsPlanetRegion> Regions = new();

    /// <summary>
    ///     When each held region was last wanted, so that one nobody needs any more can be dropped.
    /// </summary>
    public readonly Dictionary<Vector2i, TimeSpan> LastUsed = new();

    public KsPlanetTerrain(int width, int height, bool wrap, int[] tilePalette, EntProtoId?[] entityPalette, List<KsPlanetRuinPlacement> ruins)
    {
        Width = width;
        Height = height;
        Wrap = wrap;
        Origin = new Vector2i(-width / 2, -height / 2);
        TilePalette = tilePalette;
        EntityPalette = entityPalette;
        Ruins = ruins;
    }

    /// <summary>
    ///     Width and height in tiles, centred on the map origin.
    /// </summary>
    public Vector2i Size => new(Width, Height);

    /// <summary>
    ///     World tiles the planet covers.
    /// </summary>
    public Box2i Bounds => new(Origin, Origin + new Vector2i(Width, Height));

    public int RegionsX => Width / KsPlanetRegion.Size;

    public int RegionsY => Height / KsPlanetRegion.Size;

    /// <summary>
    ///     The region a world tile on the planet is in, or false if it's off the planet.
    /// </summary>
    public bool TryGetRegionIndex(Vector2i tile, out Vector2i region)
    {
        var x = tile.X - Origin.X;
        var y = tile.Y - Origin.Y;

        if (x < 0 || y < 0 || x >= Width || y >= Height)
        {
            region = default;
            return false;
        }

        region = new Vector2i(x / KsPlanetRegion.Size, y / KsPlanetRegion.Size);
        return true;
    }

    /// <summary>
    ///     The tile and entity values at a world tile, if its region is held.
    /// </summary>
    public bool TryGet(Vector2i tile, out byte tileValue, out byte entityValue)
    {
        tileValue = 0;
        entityValue = 0;

        if (!TryGetRegionIndex(tile, out var regionIndex) || !Regions.TryGetValue(regionIndex, out var region))
            return false;

        var x = tile.X - Origin.X - regionIndex.X * KsPlanetRegion.Size;
        var y = tile.Y - Origin.Y - regionIndex.Y * KsPlanetRegion.Size;
        var index = y * KsPlanetRegion.Size + x;
        tileValue = region.Tiles[index];
        entityValue = region.Entities[index];
        return true;
    }

    /// <summary>
    ///     The world tile on the planet that a tile past an edge stands for, if the planet wraps.
    /// </summary>
    public Vector2i WrapTile(Vector2i tile)
    {
        if (!Wrap)
            return tile;

        var x = KsPlanetWrap.Mod(tile.X - Origin.X, Width) + Origin.X;
        var y = KsPlanetWrap.Mod(tile.Y - Origin.Y, Height) + Origin.Y;
        return new Vector2i(x, y);
    }
}

/// <summary>
///     A whole planet assembled from all of its regions, as plain arrays. For tests and tools: the game itself only
///         ever holds the regions in use (<see cref="KsPlanetTerrain"/>).
/// </summary>
public sealed class KsPlanetLayout
{
    public readonly int Width;
    public readonly int Height;
    public readonly bool Wrap;
    public readonly Vector2i Origin;

    public readonly byte[] Tiles;
    public readonly byte[] Entities;
    public readonly int[] TilePalette;
    public readonly EntProtoId?[] EntityPalette;
    public readonly Dictionary<Vector2i, List<KsPlanetPlacement>> Placements;
    public readonly List<KsPlanetRuinPlacement> Ruins;

    public KsPlanetLayout(KsPlanetTerrain terrain, IEnumerable<KsPlanetRegion> regions)
    {
        Width = terrain.Width;
        Height = terrain.Height;
        Wrap = terrain.Wrap;
        Origin = terrain.Origin;
        TilePalette = terrain.TilePalette;
        EntityPalette = terrain.EntityPalette;
        Ruins = terrain.Ruins;
        Tiles = new byte[Width * Height];
        Entities = new byte[Width * Height];
        Placements = new Dictionary<Vector2i, List<KsPlanetPlacement>>();

        foreach (var region in regions)
        {
            for (var y = 0; y < KsPlanetRegion.Size; y++)
            {
                var from = y * KsPlanetRegion.Size;
                var to = (region.Index.Y * KsPlanetRegion.Size + y) * Width + region.Index.X * KsPlanetRegion.Size;
                Array.Copy(region.Tiles, from, Tiles, to, KsPlanetRegion.Size);
                Array.Copy(region.Entities, from, Entities, to, KsPlanetRegion.Size);
            }

            foreach (var (chunk, list) in region.Placements)
            {
                Placements[chunk] = list;
            }
        }
    }

    public Box2i Bounds => new(Origin, Origin + new Vector2i(Width, Height));

    /// <summary>
    ///     Array index of a world tile, or false if it's off the planet.
    /// </summary>
    public bool TryGetIndex(Vector2i tile, out int index)
    {
        var x = tile.X - Origin.X;
        var y = tile.Y - Origin.Y;

        if (x < 0 || y < 0 || x >= Width || y >= Height)
        {
            index = -1;
            return false;
        }

        index = y * Width + x;
        return true;
    }

    public Vector2i WrapTile(Vector2i tile)
    {
        if (!Wrap)
            return tile;

        var x = KsPlanetWrap.Mod(tile.X - Origin.X, Width) + Origin.X;
        var y = KsPlanetWrap.Mod(tile.Y - Origin.Y, Height) + Origin.Y;
        return new Vector2i(x, y);
    }
}

/// <param name="Id">The planet tile index it spawns on: unique within the planet, whichever region made it.</param>
public readonly record struct KsPlanetPlacement(int Id, Vector2i Tile, EntProtoId Prototype);

/// <param name="Bounds">World tiles kept clear for it.</param>
public readonly record struct KsPlanetRuinPlacement(
    int Id,
    ProtoId<KsPlanetRuinPrototype> Ruin,
    Box2i Bounds,
    Vector2i Centre,
    int Seed);
