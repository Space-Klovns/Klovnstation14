using Content.Shared._KS14.Planet;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Planet;

/// <summary>
///     A planet's terrain, laid out once and then only read. One byte per tile for the tile and one for the entity on
///         it, each an index into a palette, so a 1024x1024 planet takes 2 MB.
/// </summary>
/// <remarks>
///     Index (0, 0) is the world tile <see cref="Origin"/>, the planet's south-west corner. Built from the prototype,
///         seed and the grids on the map when it was laid out, so it never needs saving.
/// </remarks>
public sealed class KsPlanetLayout
{
    /// <summary>
    ///     Side of a streaming chunk in tiles. Matches grid chunks, so a streamed chunk is one SetTiles.
    /// </summary>
    public const int ChunkSize = 16;

    /// <summary>
    ///     The <see cref="Tiles"/> value of the planet's base tile, which is always laid first.
    /// </summary>
    public const byte BaseTileIndex = 0;

    public readonly int Width;
    public readonly int Height;
    public readonly bool Wrap;
    public readonly Vector2i Origin;

    public readonly byte[] Tiles;
    public readonly byte[] Entities;

    /// <summary>
    ///     Tile type ids, by <see cref="Tiles"/> value.
    /// </summary>
    public readonly int[] TilePalette;

    /// <summary>
    ///     Entity prototypes, by <see cref="Entities"/> value. Entry 0 is null: no entity.
    /// </summary>
    public readonly EntProtoId?[] EntityPalette;

    /// <summary>
    ///     One-off spawns (mobs, geysers) by the world chunk they are in.
    /// </summary>
    public readonly Dictionary<Vector2i, List<KsPlanetPlacement>> Placements;

    public readonly List<KsPlanetRuinPlacement> Ruins;

    public KsPlanetLayout(
        int width,
        int height,
        bool wrap,
        byte[] tiles,
        byte[] entities,
        int[] tilePalette,
        EntProtoId?[] entityPalette,
        Dictionary<Vector2i, List<KsPlanetPlacement>> placements,
        List<KsPlanetRuinPlacement> ruins)
    {
        Width = width;
        Height = height;
        Wrap = wrap;
        Origin = new Vector2i(-width / 2, -height / 2);
        Tiles = tiles;
        Entities = entities;
        TilePalette = tilePalette;
        EntityPalette = entityPalette;
        Placements = placements;
        Ruins = ruins;
    }

    /// <summary>
    ///     World tiles the planet covers.
    /// </summary>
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

/// <param name="Id">Unique within its planet, so a spawned placement is never spawned again.</param>
public readonly record struct KsPlanetPlacement(int Id, Vector2i Tile, EntProtoId Prototype);

/// <param name="Bounds">World tiles kept clear for it.</param>
public readonly record struct KsPlanetRuinPlacement(
    int Id,
    ProtoId<KsPlanetRuinPrototype> Ruin,
    Box2i Bounds,
    Vector2i Centre,
    int Seed);
