using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;
using Content.Shared.Procedural.DungeonGenerators;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3): dispatch for the fork's dungeon layers and the helpers they
// share. Stock configs never reach anything here except KsPackAllowed, which keeps every non-opt-in pack.
public sealed partial class DungeonJob
{
    /// <summary>
    ///     The four sides of a room, in the order the fork layers walk them.
    /// </summary>
    private static readonly Direction[] KsSides = [Direction.North, Direction.East, Direction.South, Direction.West];

    /// <summary>
    ///     Runs a fork-owned layer. False if <paramref name="layer"/> is not one.
    /// </summary>
    private async Task<bool> RunKlovnLayer(
        List<Dungeon> dungeons,
        Vector2i position,
        IDunGenLayer layer,
        HashSet<Vector2i> reservedTiles,
        Random random)
    {
        if (layer is not (KsRoomLinkDunGen or KsCorridorNetworkDunGen or KsCoreDunGen or KsSectorDunGen or KsCoreDressingDunGen
                or KsCorridorDressingDunGen))
            return false;

        if (dungeons.Count == 0)
        {
            _sawmill.Warning($"Skipping {layer.GetType()} for {_gen} with seed {_seed}: no dungeon to act on");
            return true;
        }

        switch (layer)
        {
            case KsRoomLinkDunGen link:
                await KsPostGen(link, dungeons[^1], reservedTiles, random);
                break;
            case KsCorridorNetworkDunGen network:
                await KsPostGen(network, dungeons[^1], reservedTiles, random);
                break;
            case KsCoreDunGen core:
                await KsPostGen(core, dungeons[^1], position, reservedTiles, random);
                break;
            case KsSectorDunGen sector:
                await KsPostGen(sector, dungeons[^1], position, reservedTiles, random);
                break;
            case KsCoreDressingDunGen dressing:
                await KsPostGen(dressing, dungeons[^1], reservedTiles, random);
                break;
            case KsCorridorDressingDunGen corridorDressing:
                await KsPostGen(corridorDressing, dungeons[^1], reservedTiles, random);
                break;
        }

        return true;
    }

    /// <summary>
    ///     Whether <paramref name="prefab"/> may place <paramref name="pack"/>: the packs it lists, or with no list
    ///         every pack that is not opt-in, which is every pack upstream has.
    /// </summary>
    private static bool KsPackAllowed(PrefabDunGen prefab, DungeonRoomPackPrototype pack)
    {
        if (prefab.KsPacks == null)
            return !pack.KsOptIn;

        foreach (var packId in prefab.KsPacks)
        {
            if (packId.Id == pack.ID)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The exterior tile at the middle of one side of a room; the same tiles <c>SetDungeonEntrance</c> uses.
    /// </summary>
    private static Vector2i KsSideDoor(DungeonRoom room, Direction side)
    {
        var bounds = room.Bounds;

        return side switch
        {
            Direction.East => new Vector2i(bounds.Right + 1, bounds.Bottom + bounds.Height / 2),
            Direction.North => new Vector2i(bounds.Left + bounds.Width / 2, bounds.Top + 1),
            Direction.West => new Vector2i(bounds.Left - 1, bounds.Bottom + bounds.Height / 2),
            Direction.South => new Vector2i(bounds.Left + bounds.Width / 2, bounds.Bottom - 1),
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, null),
        };
    }

    /// <summary>
    ///     The side of <paramref name="room"/> an exterior tile lies on, or null for a corner or any other tile.
    ///         <see cref="DungeonRoom.Bounds"/> is inclusive of its right and top tiles.
    /// </summary>
    private static Direction? KsSideOf(DungeonRoom room, Vector2i tile)
    {
        var bounds = room.Bounds;
        var withinX = tile.X >= bounds.Left && tile.X <= bounds.Right;
        var withinY = tile.Y >= bounds.Bottom && tile.Y <= bounds.Top;

        if (withinY && tile.X == bounds.Right + 1)
            return Direction.East;

        if (withinY && tile.X == bounds.Left - 1)
            return Direction.West;

        if (withinX && tile.Y == bounds.Top + 1)
            return Direction.North;

        if (withinX && tile.Y == bounds.Bottom - 1)
            return Direction.South;

        return null;
    }

    /// <summary>
    ///     Every door of a room: its entrances, plus a shared-wall door listed on its partner (a gap-1 link's door
    ///         is in one room's entrances only, so the entrance layer spawns one door there).
    /// </summary>
    private static void KsRoomDoors(Dungeon dungeon, int roomIndex, List<Vector2i> doors)
    {
        doors.Clear();
        doors.AddRange(dungeon.Rooms[roomIndex].Entrances);

        foreach (var connection in dungeon.KsConnections)
        {
            if (connection.Kind != KsDungeonConnectionKind.Link)
                continue;

            if (connection.RoomA == roomIndex && !doors.Contains(connection.DoorA))
                doors.Add(connection.DoorA);

            if (connection.RoomB == roomIndex && !doors.Contains(connection.DoorB))
                doors.Add(connection.DoorB);
        }
    }

    /// <summary>
    ///     Which room each room tile belongs to.
    /// </summary>
    private static Dictionary<Vector2i, int> KsRoomIndexByTile(Dungeon dungeon)
    {
        var roomByTile = new Dictionary<Vector2i, int>(dungeon.RoomTiles.Count);

        for (var i = 0; i < dungeon.Rooms.Count; i++)
        {
            foreach (var tile in dungeon.Rooms[i].Tiles)
            {
                roomByTile.TryAdd(tile, i);
            }
        }

        return roomByTile;
    }

    /// <summary>
    ///     Which rooms each room-exterior tile borders.
    /// </summary>
    private static Dictionary<Vector2i, List<int>> KsExteriorRoomsByTile(Dungeon dungeon)
    {
        var roomsByTile = new Dictionary<Vector2i, List<int>>(dungeon.RoomExteriorTiles.Count);

        for (var i = 0; i < dungeon.Rooms.Count; i++)
        {
            foreach (var tile in dungeon.Rooms[i].Exterior)
            {
                if (!roomsByTile.TryGetValue(tile, out var rooms))
                {
                    rooms = new List<int>(1);
                    roomsByTile[tile] = rooms;
                }

                rooms.Add(i);
            }
        }

        return roomsByTile;
    }

    /// <summary>
    ///     Whether nothing impassable is anchored on a tile.
    /// </summary>
    private bool KsTileFree(Vector2i tile)
    {
        return _anchorable.TileFree((_gridUid, _grid), tile, DungeonSystem.CollisionLayer, DungeonSystem.CollisionMask);
    }

    private static int KsChebyshev(Vector2i a, Vector2i b)
    {
        return Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }
}
