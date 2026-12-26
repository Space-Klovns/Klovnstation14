using Content.Shared._KS14.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared.Procedural;

// Same-folder partial of Dungeon (CONTRIBUTING §3): what the fork's layers record. Stock layers never write these,
// beyond PrefabDunGen recording its preset and packs.
public sealed partial class Dungeon
{
    /// <summary>
    ///     Connections made by fork layers, in the order made. Empty for stock configs.
    /// </summary>
    public readonly List<KsDungeonConnection> KsConnections = new();

    /// <summary>
    ///     Every door tile a fork layer made or took over. <c>EntranceFlankDunGen</c> never puts a window on one, so
    ///         two doors may sit side by side. Empty for stock configs.
    /// </summary>
    public readonly HashSet<Vector2i> KsDoorTiles = new();

    /// <summary>
    ///     The preset <c>PrefabDunGen</c> picked, if it made this dungeon.
    /// </summary>
    public ProtoId<DungeonPresetPrototype>? KsPreset;

    /// <summary>
    ///     The room packs <c>PrefabDunGen</c> placed, in slot order.
    /// </summary>
    public readonly List<ProtoId<DungeonRoomPackPrototype>> KsPacks = new();

    /// <summary>
    ///     The structural core <c>KsCoreDunGen</c> built in this dungeon, if one did.
    /// </summary>
    public KsDungeonCore? KsCore;

    /// <summary>
    ///     Which part of the dungeon a room is in: the core's rooms, its connector rooms, gate rooms
    ///         (<see cref="Dungeon.KsSectors"/>), or everything else. Never <see cref="KsDungeonRegion.Belt"/>: see
    ///         <see cref="KsAreaOf"/>.
    /// </summary>
    public KsDungeonRegion KsRegionOf(int roomIndex)
    {
        if (KsCore == null)
            return KsDungeonRegion.Outer;

        if (KsCore.CoreRooms.Contains(roomIndex))
            return KsDungeonRegion.Core;

        if (KsSectors != null && KsSectors.IsGate(roomIndex))
            return KsDungeonRegion.Gate;

        return KsCore.IsConnector(roomIndex) ? KsDungeonRegion.Connector : KsDungeonRegion.Outer;
    }
}

public enum KsDungeonRegion : byte
{
    Outer,
    Connector,
    Core,

    /// <summary>
    ///     An outer room inside the belt's square; only ever from <see cref="Dungeon.KsAreaOf"/>.
    /// </summary>
    Belt,

    /// <summary>
    ///     A gate room between the belt and a sector, or two sectors.
    /// </summary>
    Gate,
}

/// <summary>
///     A dungeon's structural core: a square of its own, walled off from the rest, entered only through its connector
///         rooms.
/// </summary>
public sealed class KsDungeonCore
{
    /// <summary>
    ///     The core's square, in grid tiles, exclusive of its right and top.
    /// </summary>
    public Box2i Bounds;

    public ProtoId<KsDungeonCorePrototype> Layout;

    /// <summary>
    ///     The core's rooms, as indices into <see cref="Dungeon.Rooms"/>, connector rooms not included.
    /// </summary>
    public readonly List<int> CoreRooms = new();

    /// <summary>
    ///     The room in the layout's generator slot, if it has one.
    /// </summary>
    public int? GeneratorRoom;

    public readonly List<KsDungeonConnector> Connectors = new();

    /// <summary>
    ///     The fewest connector rooms the core is entered through that its layer allows
    ///         (<see cref="Content.Shared._KS14.Procedural.KsCoreDunGen.MinConnectors"/>).
    /// </summary>
    public int MinConnectors;

    /// <summary>
    ///     Every corridor tile inside the core, widened.
    /// </summary>
    public readonly HashSet<Vector2i> CoreCorridorTiles = new();

    /// <summary>
    ///     Whether a tile is inside the core's square.
    /// </summary>
    public bool Contains(Vector2i tile)
    {
        return tile.X >= Bounds.Left && tile.X < Bounds.Right && tile.Y >= Bounds.Bottom && tile.Y < Bounds.Top;
    }

    /// <summary>
    ///     How many tiles a tile is from the core's edge: 0 for a tile on its outermost ring, more further in, and
    ///         negative outside (-1 just beyond the edge).
    /// </summary>
    public int DepthOf(Vector2i tile)
    {
        var inside = Math.Min(
            Math.Min(tile.X - Bounds.Left, Bounds.Right - 1 - tile.X),
            Math.Min(tile.Y - Bounds.Bottom, Bounds.Top - 1 - tile.Y));

        if (inside >= 0)
            return inside;

        // Outside: the Chebyshev distance to the square, negated.
        var outsideX = Math.Max(Math.Max(Bounds.Left - tile.X, tile.X - (Bounds.Right - 1)), 0);
        var outsideY = Math.Max(Math.Max(Bounds.Bottom - tile.Y, tile.Y - (Bounds.Top - 1)), 0);
        return -Math.Max(outsideX, outsideY);
    }

    /// <summary>
    ///     Whether a room index is one of the core's connector rooms.
    /// </summary>
    public bool IsConnector(int roomIndex)
    {
        foreach (var connector in Connectors)
        {
            if (connector.Room == roomIndex)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The structural core of whichever dungeon has one, its room indices shifted to index every dungeon's rooms one
    ///         after another. Null if none has a core.
    /// </summary>
    public static KsDungeonCore? Flatten(IReadOnlyList<Dungeon> dungeons)
    {
        var offset = 0;
        foreach (var dungeon in dungeons)
        {
            if (dungeon.KsCore is { } core)
                return core.Shifted(offset);

            offset += dungeon.Rooms.Count;
        }

        return null;
    }

    private KsDungeonCore Shifted(int roomOffset)
    {
        var shifted = new KsDungeonCore
        {
            Bounds = Bounds,
            Layout = Layout,
            MinConnectors = MinConnectors,
            GeneratorRoom = GeneratorRoom + roomOffset,
        };

        foreach (var roomIndex in CoreRooms)
        {
            shifted.CoreRooms.Add(roomIndex + roomOffset);
        }

        foreach (var connector in Connectors)
        {
            shifted.Connectors.Add(connector with { Room = connector.Room + roomOffset });
        }

        shifted.CoreCorridorTiles.UnionWith(CoreCorridorTiles);
        return shifted;
    }
}

/// <summary>
///     A connector room of a core: its index into <see cref="Dungeon.Rooms"/>, the connector room prototype it was
///         made from, its door out of the core (<paramref name="OuterDoor"/>, just beyond the core's edge, opening
///         <paramref name="Outward"/>) and its door into it. <paramref name="Joined"/>: a corridor reached both doors.
/// </summary>
public record struct KsDungeonConnector(
    int Room,
    ProtoId<KsDungeonConnectorRoomPrototype> Prototype,
    Vector2i OuterDoor,
    Vector2i InnerDoor,
    Direction Outward,
    bool Joined);

public enum KsDungeonConnectionKind : byte
{
    /// <summary>
    ///     A direct door, or a short passage with a door at each end, between two facing rooms.
    /// </summary>
    Link,

    /// <summary>
    ///     A corridor of the spanning tree that joins every room.
    /// </summary>
    Corridor,

    /// <summary>
    ///     A corridor for a door the spanning tree did not reach.
    /// </summary>
    Spur,

    /// <summary>
    ///     An extra corridor that shortens a long walk.
    /// </summary>
    Loop,
}

/// <summary>
///     One connection between two rooms. <paramref name="RoomA"/> and <paramref name="RoomB"/> index
///         <see cref="Dungeon.Rooms"/>; <paramref name="DoorA"/> and <paramref name="DoorB"/> are the door tiles at
///         each end, the same tile for a shared-wall link. A link's passage is the straight run strictly between them.
/// </summary>
public readonly record struct KsDungeonConnection(
    KsDungeonConnectionKind Kind,
    int RoomA,
    int RoomB,
    Vector2i DoorA,
    Vector2i DoorB);
