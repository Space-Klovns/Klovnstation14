using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Atmos.HazeEdges;

/// <summary>
///     The <see cref="KsHazeEdges"/> of the same tiles as the <see cref="KsVaporHazeChunk"/> of that index, a bit for each in
///         the order of its tiles. Never changed once it is sent; a newer one takes its place.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsHazeEdgeChunk(Vector2i index)
{
    public readonly Vector2i Index = index;

    public ulong North;
    public ulong East;
    public ulong South;
    public ulong West;
    public ulong Full;

    /// <summary>
    ///     Server only: when a tile last changed.
    /// </summary>
    [NonSerialized]
    public GameTick LastUpdate;

    public bool IsEmpty => (North | East | South | West | Full) == 0;

    /// <param name="tileIndex">As in <see cref="KsVaporHazeChunk.Tiles"/>.</param>
    public KsHazeEdges Get(int tileIndex)
    {
        return (KsHazeEdges)(Bit(North, 0) | Bit(East, 1) | Bit(South, 2) | Bit(West, 3) | Bit(Full, 4));

        ulong Bit(ulong tiles, int edge) => (tiles >> tileIndex & 1) << edge;
    }

    public void Set(int tileIndex, KsHazeEdges edges)
    {
        North = With(North, KsHazeEdges.North);
        East = With(East, KsHazeEdges.East);
        South = With(South, KsHazeEdges.South);
        West = With(West, KsHazeEdges.West);
        Full = With(Full, KsHazeEdges.Full);
        return;

        ulong With(ulong tiles, KsHazeEdges edge)
        {
            var bit = 1UL << tileIndex;
            return (edges & edge) != 0 ? tiles | bit : tiles & ~bit;
        }
    }

    public bool HasSameEdges(KsHazeEdgeChunk other)
    {
        return North == other.North
               && East == other.East
               && South == other.South
               && West == other.West
               && Full == other.Full;
    }
}
