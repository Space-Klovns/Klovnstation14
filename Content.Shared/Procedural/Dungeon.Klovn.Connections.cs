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
}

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
