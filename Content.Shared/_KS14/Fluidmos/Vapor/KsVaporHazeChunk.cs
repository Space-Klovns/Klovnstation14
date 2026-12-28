using Content.Shared.Atmos.EntitySystems;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Fluidmos.Vapor;

/// <summary>
///     The haze over a square of a grid's tiles. Clients never change one; a newer one takes its place.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVaporHazeChunk(Vector2i index)
{
    /// <summary>
    ///     Tiles along a side, the same as the gas overlay's.
    /// </summary>
    public const int Size = SharedGasTileOverlaySystem.ChunkSize;

    public readonly Vector2i Index = index;

    /// <summary>
    ///     Row by row from the bottom left.
    /// </summary>
    public readonly KsVaporHazeTile[] Tiles = new KsVaporHazeTile[Size * Size];

    /// <summary>
    ///     Server only: when a tile last changed.
    /// </summary>
    [NonSerialized]
    public GameTick LastUpdate;

    public static Vector2i GetIndex(Vector2i tile)
    {
        return SharedGasTileOverlaySystem.GetGasChunkIndices(tile);
    }

    public Vector2i GetTile(int tileIndex)
    {
        return Index * Size + new Vector2i(tileIndex % Size, tileIndex / Size);
    }

    /// <returns>Where in <see cref="Tiles"/> a tile of this chunk is.</returns>
    public int GetTileIndex(Vector2i tile)
    {
        var offset = tile - Index * Size;
        return offset.X + offset.Y * Size;
    }
}
