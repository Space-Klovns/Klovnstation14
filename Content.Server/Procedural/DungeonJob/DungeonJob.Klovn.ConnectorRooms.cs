using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;
using Content.Shared.Whitelist;
using Robust.Shared.Random;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3): the rooms whose two doors are declared by a
// KsDungeonConnectorRoomPrototype - a core's connectors and the sectors' gates.
public sealed partial class DungeonJob
{
    /// <summary>
    ///     Puts connector rooms in some of the layout's connector slots, as many as the layer asks for, on different
    ///         sides of the core where it can, each turned so its outer door faces out of the core.
    /// </summary>
    private async Task KsPlaceConnectors(
        KsCoreDunGen gen,
        KsDungeonCorePrototype layout,
        Dungeon dungeon,
        KsDungeonCore core,
        Matrix3x2 coreTransform,
        HashSet<Vector2i> reservedTiles,
        Random random)
    {
        var connectorRooms = KsConnectorRoomPool(gen.ConnectorRooms, straightOnly: false);

        var count = random.Next(gen.MinConnectors, gen.MaxConnectors + 1);
        var slotOrder = new List<int>(layout.Connectors.Count);
        for (var i = 0; i < layout.Connectors.Count; i++)
        {
            slotOrder.Add(i);
        }

        random.Shuffle(slotOrder);

        // One per side first, then the rest in the same order if more are wanted than there are sides.
        var chosen = new List<int>(count);
        var sides = new HashSet<Direction>();

        foreach (var slotIndex in slotOrder)
        {
            if (chosen.Count < count && sides.Add(layout.Connectors[slotIndex].Outward))
                chosen.Add(slotIndex);
        }

        foreach (var slotIndex in slotOrder)
        {
            if (chosen.Count < count && !chosen.Contains(slotIndex))
                chosen.Add(slotIndex);
        }

        foreach (var slotIndex in chosen)
        {
            var slot = layout.Connectors[slotIndex];

            if (KsTryPlaceFixedDoorRoom(connectorRooms, slot.Bounds, coreTransform, slot.Outward, dungeon, reservedTiles, random) is { } placed)
            {
                var outward = KsSideOf(dungeon.Rooms[placed.Room], placed.Outer) ?? slot.Outward;
                core.Connectors.Add(new KsDungeonConnector(placed.Room, placed.Prototype.ID, placed.Outer, placed.Inner, outward, Joined: false));
            }
            else
            {
                _sawmill.Error($"{_gen}: no connector room fits the {slot.Bounds.Size} slot of core layout {core.Layout} facing {slot.Outward}");
            }

            await SuspendDungeon();

            if (!ValidateResume())
                return;
        }
    }

    /// <summary>
    ///     Every connector room whose <c>dungeonRoom</c> has a tag the whitelist names, sorted by id so draws are
    ///         deterministic; with <paramref name="straightOnly"/>, only those whose two doors are on opposite sides.
    /// </summary>
    private List<KsDungeonConnectorRoomPrototype> KsConnectorRoomPool(EntityWhitelist whitelist, bool straightOnly)
    {
        var pool = new List<KsDungeonConnectorRoomPrototype>();

        foreach (var connector in _prototype.EnumeratePrototypes<KsDungeonConnectorRoomPrototype>())
        {
            if (straightOnly && connector.Outer.Side.GetOpposite() != connector.Inner.Side)
                continue;

            if (KsWhitelisted(whitelist, _prototype.Index(connector.Room)))
                pool.Add(connector);
        }

        pool.Sort((x, y) => string.Compare(x.ID, y.ID, StringComparison.Ordinal));
        return pool;
    }

    /// <summary>
    ///     Puts a connector room in a slot (<paramref name="slotBounds"/>, in the frame of
    ///         <paramref name="parentTransform"/>): the candidates of the slot's size either way round, shuffled, each
    ///         tried in every quarter turn from a random one until one fills the slot with its outer door facing
    ///         <paramref name="outward"/> (any way, if null). Spawns and adds the room, its two doors as entrances and
    ///         fork door tiles. Null if none fits. Used for core connectors and gates alike.
    /// </summary>
    private KsPlacedFixedDoorRoom? KsTryPlaceFixedDoorRoom(
        List<KsDungeonConnectorRoomPrototype> pool,
        Box2i slotBounds,
        Matrix3x2 parentTransform,
        Direction? outward,
        Dungeon dungeon,
        HashSet<Vector2i> reservedTiles,
        Random random)
    {
        var slotSize = slotBounds.Size;
        var candidates = new List<KsDungeonConnectorRoomPrototype>();

        foreach (var connector in pool)
        {
            var size = _prototype.Index(connector.Room).Size;
            if (size == slotSize || new Vector2i(size.Y, size.X) == slotSize)
                candidates.Add(connector);
        }

        random.Shuffle(candidates);

        foreach (var connector in candidates)
        {
            var roomPrototype = _prototype.Index(connector.Room);
            var start = random.Next(4);

            for (var j = 0; j < 4; j++)
            {
                var rotation = new Angle((start + j) % 4 * Math.PI / 2);
                var slotTransform = Matrix3Helpers.CreateTransform(slotBounds.Center, rotation);

                // Turned into the slot, the room must fill it and, for a core connector, face its outer door outwards.
                var turnedSize = (start + j) % 2 == 0 ? roomPrototype.Size : new Vector2i(roomPrototype.Size.Y, roomPrototype.Size.X);
                if (turnedSize != slotSize)
                    continue;

                if (outward is { } facing)
                {
                    var outerEdge = KsConnectorTile(roomPrototype, connector.Outer, slotTransform, beyondEdge: false);
                    var outerDoor = KsConnectorTile(roomPrototype, connector.Outer, slotTransform, beyondEdge: true);
                    if (outerDoor - outerEdge != facing.ToIntVec())
                        continue;
                }

                var roomTransform = Matrix3x2.Multiply(slotTransform, parentTransform);
                return KsSpawnFixedDoorRoom(connector, roomPrototype, roomTransform, dungeon, reservedTiles);
            }
        }

        return null;
    }

    /// <summary>
    ///     Spawns a connector room and adds it to the dungeon, its two doors as entrances and fork door tiles.
    /// </summary>
    private KsPlacedFixedDoorRoom KsSpawnFixedDoorRoom(
        KsDungeonConnectorRoomPrototype connector,
        DungeonRoomPrototype roomPrototype,
        Matrix3x2 roomTransform,
        Dungeon dungeon,
        HashSet<Vector2i> reservedTiles)
    {
        _dungeon.SpawnRoom(_gridUid, _grid, roomTransform, roomPrototype, reservedTiles);

        var room = KsBuildDungeonRoom(roomPrototype, roomTransform, reservedTiles);
        var outer = KsConnectorTile(roomPrototype, connector.Outer, roomTransform, beyondEdge: true);
        var inner = KsConnectorTile(roomPrototype, connector.Inner, roomTransform, beyondEdge: true);
        room.Entrances.Add(outer);
        room.Entrances.Add(inner);
        dungeon.KsDoorTiles.Add(outer);
        dungeon.KsDoorTiles.Add(inner);

        var roomIndex = dungeon.Rooms.Count;
        dungeon.AddRoom(room);
        KsRegisterRoom(dungeon, roomIndex, roomPrototype, roomTransform);
        return new KsPlacedFixedDoorRoom(roomIndex, connector, outer, inner);
    }

    /// <summary>
    ///     A connector room <see cref="KsTryPlaceFixedDoorRoom"/> placed: its index into <see cref="Dungeon.Rooms"/>
    ///         and its doors, past its prototype's declared outer and inner edge tiles.
    /// </summary>
    private readonly record struct KsPlacedFixedDoorRoom(int Room, KsDungeonConnectorRoomPrototype Prototype, Vector2i Outer, Vector2i Inner);

    /// <summary>
    ///     A door of a connector room (<paramref name="beyondEdge"/>), or the edge tile behind it, through
    ///         <paramref name="transform"/>.
    /// </summary>
    internal static Vector2i KsConnectorTile(DungeonRoomPrototype room, KsConnectorDoor connectorDoor, Matrix3x2 transform, bool beyondEdge)
    {
        var size = room.Size;
        var beyond = beyondEdge ? 1 : 0;

        var local = connectorDoor.Side switch
        {
            Direction.South => new Vector2i(connectorDoor.Offset, -beyond),
            Direction.North => new Vector2i(connectorDoor.Offset, size.Y - 1 + beyond),
            Direction.West => new Vector2i(-beyond, connectorDoor.Offset),
            Direction.East => new Vector2i(size.X - 1 + beyond, connectorDoor.Offset),
            _ => throw new ArgumentOutOfRangeException(nameof(connectorDoor), connectorDoor.Side, null),
        };

        // Tile centres about the room's centre, as SpawnRoom places them.
        var centred = new Vector2(local.X + 0.5f - size.X / 2f, local.Y + 0.5f - size.Y / 2f);
        return Vector2.Transform(centred, transform).Floored();
    }
}
