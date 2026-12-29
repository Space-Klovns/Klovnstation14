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
    public ulong Full;

    /// <summary>
    ///     Server only: when a tile last changed.
    /// </summary>
    [NonSerialized]
    public GameTick LastUpdate;

    public bool IsEmpty => (North | East | Full) == 0;

    /// <param name="tileIndex">As in <see cref="KsVaporHazeChunk.Tiles"/>.</param>
    public KsHazeEdges Get(int tileIndex)
    {
        return (KsHazeEdges)(North >> tileIndex & 1 | (East >> tileIndex & 1) << 1 | (Full >> tileIndex & 1) << 2);
    }

    public void Set(int tileIndex, KsHazeEdges edges)
    {
        var bit = 1UL << tileIndex;
        North = (edges & KsHazeEdges.North) != 0 ? North | bit : North & ~bit;
        East = (edges & KsHazeEdges.East) != 0 ? East | bit : East & ~bit;
        Full = (edges & KsHazeEdges.Full) != 0 ? Full | bit : Full & ~bit;
    }

    public bool HasSameEdges(KsHazeEdgeChunk other)
    {
        return North == other.North && East == other.East && Full == other.Full;
    }
}
