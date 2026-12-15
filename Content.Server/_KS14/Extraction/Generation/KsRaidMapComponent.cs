using Content.Shared.Procedural;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     On a raid map entity: what it was made from and where things on it are. Raid maps are never saved, so none of
///         this is a <c>[DataField]</c>.
/// </summary>
/// <remarks>
///     The map itself is plain: air, light and parallax, no grid. The facility is a grid of its own on it,
///         <see cref="GridUid"/>, pinned in place with its tiles locked; every tile below is a tile of that grid.
///         Anything parented straight to the map is outside the facility, in raw bluespace.
/// </remarks>
[RegisterComponent, Access(typeof(KsRaidGenerationJob), typeof(KsRaidLayoutSystem), typeof(Hazards.KsRaidBreachSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsRaidMapComponent : Component
{
    [ViewVariables]
    public EntityUid RuleUid;

    /// <summary>
    ///     The facility's grid.
    /// </summary>
    [ViewVariables]
    public EntityUid GridUid;

    [ViewVariables]
    public int RaidIndex;

    [ViewVariables]
    public ProtoId<KsRaidThemePrototype> Theme;

    [ViewVariables]
    public int Seed;

    /// <summary>
    ///     How many tries it took to make this map.
    /// </summary>
    [ViewVariables]
    public int Attempts;

    [ViewVariables]
    public List<Vector2i> InsertionTiles = new();

    /// <summary>
    ///     Deploy points beyond <see cref="InsertionTiles"/> (<see cref="KsRaidThemePrototype.ExtraInsertionCount"/>):
    ///         only deploying reads them. Kept apart because everything else that reads the insertions (walking
    ///         distance, zones, extraction and NPC placement, reservations, hazard reach) must not move with them.
    /// </summary>
    [ViewVariables]
    public List<Vector2i> ExtraInsertionTiles = new();

    /// <summary>
    ///     Where the extraction points stand, one tile each, as many as the theme asks for.
    /// </summary>
    [ViewVariables]
    public List<Vector2i> ExtractionTiles = new();

    /// <summary>
    ///     How many of the first <see cref="ExtractionTiles"/> are the middle tiles of exit rooms, whose own entities
    ///         are the exit's points (<see cref="ExtractionPoints"/> holds the one on the tile).
    /// </summary>
    [ViewVariables]
    public int RoomExitCount;

    /// <summary>
    ///     The placed exit rooms (indices into <see cref="Rooms"/>) that are no exit because they stand nearer the
    ///         insertions than the theme lets an exit be: the job spends their pods, and the exit goes to a plain tile.
    /// </summary>
    [ViewVariables]
    public List<int> RetiredExitRooms = new();

    /// <summary>
    ///     The extraction point entities spawned on <see cref="ExtractionTiles"/>; empty when the rule names none.
    /// </summary>
    [ViewVariables]
    public List<EntityUid> ExtractionPoints = new();

    /// <summary>
    ///     Steps by foot from the nearest insertion, reachable tiles only.
    /// </summary>
    [ViewVariables]
    public Dictionary<Vector2i, int> Distance = new();

    /// <summary>
    ///     Reachable rooms only.
    /// </summary>
    [ViewVariables]
    public List<KsRaidRoom> Rooms = new();

    /// <summary>
    ///     The highest <see cref="KsRaidRoom.Zone"/> of any room.
    /// </summary>
    [ViewVariables]
    public int DeepestZone;

    /// <summary>
    ///     The structural core's square in grid tiles, exclusive of its right and top; null when the map has none.
    /// </summary>
    [ViewVariables]
    public Box2i? CoreBounds;

    /// <summary>
    ///     The core's connector rooms that can be walked to: the only ways into the core.
    /// </summary>
    [ViewVariables]
    public List<KsRaidConnector> Connectors = new();

    /// <summary>
    ///     The doorway tiles the dungeon generator put doors on (its entrances and fork door tiles). A door anywhere else
    ///         was mapped inside a room template, and the look of an area is not for it.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> DoorTiles = new();

    /// <summary>
    ///     Index into <see cref="Rooms"/> of the core's generator room, if it has one that can be walked to.
    /// </summary>
    [ViewVariables]
    public int? GeneratorRoom;

    /// <summary>
    ///     The belt's outer square in grid tiles, exclusive of its right and top (the belt is this less
    ///         <see cref="CoreBounds"/>); null on a map without one.
    /// </summary>
    [ViewVariables]
    public Box2i? BeltBounds;

    /// <summary>
    ///     The gate rooms that can be walked to: the only ways between the belt and a sector, or two sectors.
    /// </summary>
    [ViewVariables]
    public List<KsRaidGate> Gates = new();

    /// <summary>
    ///     Index = sector number (0 north-east, 1 north-west, 2 south-west, 3 south-east); empty on an unquartered map.
    /// </summary>
    [ViewVariables]
    public List<KsRaidSector> Sectors = new();

    /// <summary>
    ///     Indices into <see cref="Rooms"/> of the theme's special rooms placed this raid, in the order the dungeon
    ///         placed them. Their <see cref="KsRaidRoom.Template"/> says which is which.
    /// </summary>
    [ViewVariables]
    public List<int> SpecialRooms = new();
}

public enum KsRaidRoomRole : byte
{
    /// <summary>
    ///     Outside the core, or on a map without one: in a sector or the belt.
    /// </summary>
    Outer,

    /// <summary>
    ///     A connector room: the way from outside into the core.
    /// </summary>
    Connector,

    Core,

    /// <summary>
    ///     A gate room: the way between the belt and a sector, or two sectors.
    /// </summary>
    Gate,
}

/// <summary>
///     A gate room of a sectored map: <paramref name="Room"/> indexes <see cref="KsRaidMapComponent.Rooms"/>;
///         <paramref name="Bulkhead"/> is -1 for a belt gate. <paramref name="DoorA"/> is the outer door of a belt
///         gate, the lower-numbered sector's of a bulkhead gate, and <paramref name="Sector"/> the sector it opens on.
///         The gate room's own <see cref="KsRaidRoom.Sector"/> is -1 for a belt gate, as it stands in the belt.
/// </summary>
public readonly record struct KsRaidGate(int Room, KsGateWall Wall, int Bulkhead, int Sector, Vector2i DoorA, Vector2i DoorB);

/// <summary>
///     One sector of a quartered map: the zone drawn for it and its rooms (indices into
///         <see cref="KsRaidMapComponent.Rooms"/>, ascending, gate rooms not among them).
/// </summary>
public sealed class KsRaidSector
{
    public int Zone;

    public readonly List<int> Rooms = new();
}

/// <summary>
///     A connector room of the core: <paramref name="Room"/> indexes <see cref="KsRaidMapComponent.Rooms"/>;
///         <paramref name="OuterDoor"/> opens out of the core, <paramref name="InnerDoor"/> into it.
/// </summary>
public readonly record struct KsRaidConnector(int Room, Vector2i OuterDoor, Vector2i InnerDoor);

/// <summary>
///     A room of a raid map that can be walked to from an insertion.
/// </summary>
public sealed class KsRaidRoom
{
    public Box2i Bounds;

    /// <summary>
    ///     The dungeon room prototype it was placed from; null where the dungeon did not record one.
    /// </summary>
    public ProtoId<DungeonRoomPrototype>? Template;

    /// <summary>
    ///     What the raid may add to it, from its template; null for everything. Asked through
    ///         <see cref="KsRaidTileSystem.RoomTakes"/>.
    /// </summary>
    public KsRoomFill? Fill;

    /// <summary>
    ///     Reached tiles with no door.
    /// </summary>
    public List<Vector2i> Tiles = new();

    /// <summary>
    ///     Least distance over <see cref="Tiles"/>.
    /// </summary>
    public int Distance;

    public int Zone;

    public KsRaidRoomRole Role;

    /// <summary>
    ///     The core's generator room.
    /// </summary>
    public bool IsGenerator;

    /// <summary>
    ///     On a sectored map, the ring the room is in: core rooms the core, connector rooms and belt gates the belt,
    ///         bulkhead gates the outer ring. <see cref="KsRaidRing.Outer"/> on any other map.
    /// </summary>
    public KsRaidRing Ring;

    /// <summary>
    ///     The sector of an outer-ring room on a quartered map (a bulkhead gate's is its lower-numbered sector's); -1
    ///         otherwise.
    /// </summary>
    public int Sector = -1;

    /// <summary>
    ///     What a hazard made of the room. Read by the population and by arrivals.
    /// </summary>
    public KsRaidRoomHazard Hazard;
}

[Flags]
public enum KsRaidRoomHazard : byte
{
    None = 0,

    /// <summary>
    ///     The room the turret console is in.
    /// </summary>
    ControlRoom = 1,

    /// <summary>
    ///     Soaked in radiation: nobody is put in, and NPCs keep out.
    /// </summary>
    Hot = 2,

    /// <summary>
    ///     Opens on the void: a part of it was cut away.
    /// </summary>
    Breached = 4,
}
