using Robust.Shared.Prototypes;

namespace Content.Shared.Procedural;

// Same-folder partial of Dungeon (CONTRIBUTING §3): which prototype each room was placed from, the door rules the
// fork's layers keep for rooms whose prototype sets any, and the special rooms PrefabDunGen was asked for.
public sealed partial class Dungeon
{
    /// <summary>
    ///     The prototype of every room <c>PrefabDunGen</c> and the fork's layers placed, by index into
    ///         <see cref="Rooms"/>. Data only: nothing generated depends on it.
    /// </summary>
    public readonly Dictionary<int, ProtoId<DungeonRoomPrototype>> KsRoomPrototypes = new();

    /// <summary>
    ///     The door rules of every placed room whose prototype sets any (<c>ksDoors</c>, <c>ksDoorSides</c>,
    ///         <c>ksMaxDoors</c>), by room index, in grid tiles and sides. Empty for every room without them.
    /// </summary>
    public readonly Dictionary<int, KsDungeonRoomRules> KsRuledRooms = new();

    /// <summary>
    ///     The rooms placed for <c>PrefabDunGen</c>'s special-room requests, in the order placed.
    /// </summary>
    public readonly List<KsDungeonSpecialRoom> KsSpecialRooms = new();

    /// <summary>
    ///     Special rooms that were asked for but fit no slot of the preset, in request order. Whatever asked for them
    ///         decides what that means: a raid retries the layout.
    /// </summary>
    public readonly List<ProtoId<DungeonRoomPrototype>> KsMissingSpecialRooms = new();

    /// <summary>
    ///     Rooms with fixed doors (<c>ksDoors</c>) that <c>KsCorridorNetworkDunGen</c> could not join, by index into
    ///         <see cref="Rooms"/>, ascending: a fixed door no corridor reached was taken away, so the room has no way in.
    ///         Whatever asked for the room decides what that means: a raid retries the layout. Empty without that layer.
    /// </summary>
    public readonly List<int> KsUnreachableRooms = new();
}

/// <summary>
///     A placed room's door rules in the grid's frame. <paramref name="FixedDoors"/>: its only doors, which it was given
///         when placed; null if not fixed. <paramref name="AllowedSides"/>: the sides any other door may be on; null for
///         any. <paramref name="MaxDoors"/>: the most doors it may have; null for the layers' own caps.
/// </summary>
public readonly record struct KsDungeonRoomRules(
    ProtoId<DungeonRoomPrototype> Prototype,
    List<Vector2i>? FixedDoors,
    DirectionFlag? AllowedSides,
    int? MaxDoors);

/// <summary>
///     A room placed for a special-room request: its index into <see cref="Dungeon.Rooms"/> and its prototype.
/// </summary>
public readonly record struct KsDungeonSpecialRoom(int Room, ProtoId<DungeonRoomPrototype> Prototype);
