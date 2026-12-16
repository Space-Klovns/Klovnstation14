using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     A possible link: room A's side midpoint <see cref="DoorA"/>, walked out along <see cref="Side"/>, meets
    ///         room B after <see cref="Gap"/> empty tiles; <see cref="DoorB"/> is the last of them.
    /// </summary>
    private readonly record struct KsLinkCandidate(
        int Gap,
        bool Aligned,
        int RoomA,
        int RoomB,
        int SideIndex,
        Vector2i DoorA,
        Vector2i DoorB);

    /// <summary>
    ///     <see cref="KsRoomLinkDunGen"/>
    /// </summary>
    private async Task KsPostGen(KsRoomLinkDunGen gen, Dungeon dungeon, HashSet<Vector2i> reservedTiles, Random random)
    {
        var rooms = dungeon.Rooms;
        var roomByTile = KsRoomIndexByTile(dungeon);
        var exteriorRoomsByTile = KsExteriorRoomsByTile(dungeon);
        var candidates = new List<KsLinkCandidate>();

        for (var roomA = 0; roomA < rooms.Count; roomA++)
        {
            for (var sideIndex = 0; sideIndex < KsSides.Length; sideIndex++)
            {
                if (KsTryGetLinkCandidate(gen, dungeon, roomA, sideIndex, roomByTile, exteriorRoomsByTile, reservedTiles, out var candidate))
                    candidates.Add(candidate);
            }
        }

        // Shortest first, then those that land on the partner's own midpoint, then a fixed order.
        candidates.Sort(KsCompareLinks);

        var linkedPairs = new HashSet<(int, int)>();
        var doors = new HashSet<Vector2i>(dungeon.Entrances);
        var roomDoors = new List<Vector2i>();
        var tileDef = (ContentTileDefinition) _tileDefManager[gen.Tile];
        var coreTileDef = (ContentTileDefinition) _tileDefManager[gen.CoreTile ?? gen.Tile];
        var setTiles = new List<(Vector2i, Tile)>();

        foreach (var candidate in candidates)
        {
            // Drawn for every candidate, so the stream never depends on what was taken before.
            if (!random.Prob(gen.LinkChance))
                continue;

            var pair = (Math.Min(candidate.RoomA, candidate.RoomB), Math.Max(candidate.RoomA, candidate.RoomB));

            if (linkedPairs.Contains(pair))
                continue;

            if (!KsDoorFits(dungeon, candidate.RoomA, candidate.DoorA, candidate.DoorB, gen.MaxEntrancesPerRoom, doors, roomDoors) ||
                !KsDoorFits(dungeon, candidate.RoomB, candidate.DoorB, candidate.DoorA, gen.MaxEntrancesPerRoom, doors, roomDoors))
            {
                continue;
            }

            linkedPairs.Add(pair);

            KsCommitLink(gen, dungeon, candidate, pair, doors, setTiles, tileDef, coreTileDef, random);

            await SuspendDungeon();

            if (!ValidateResume())
                return;
        }

        _maps.SetTiles(_gridUid, _grid, setTiles);
        dungeon.Rebuild();
    }

    private static int KsCompareLinks(KsLinkCandidate x, KsLinkCandidate y)
    {
        var comparison = x.Gap.CompareTo(y.Gap);
        if (comparison != 0)
            return comparison;

        comparison = x.Aligned.CompareTo(y.Aligned);
        if (comparison != 0)
            return -comparison;

        comparison = Math.Min(x.RoomA, x.RoomB).CompareTo(Math.Min(y.RoomA, y.RoomB));
        if (comparison != 0)
            return comparison;

        comparison = Math.Max(x.RoomA, x.RoomB).CompareTo(Math.Max(y.RoomA, y.RoomB));
        if (comparison != 0)
            return comparison;

        comparison = x.SideIndex.CompareTo(y.SideIndex);
        return comparison != 0 ? comparison : x.RoomA.CompareTo(y.RoomA);
    }

    /// <summary>
    ///     Records a link's doors, passage tiles (queued in <paramref name="setTiles"/>) and connection.
    /// </summary>
    private void KsCommitLink(
        KsRoomLinkDunGen gen,
        Dungeon dungeon,
        KsLinkCandidate candidate,
        (int, int) pair,
        HashSet<Vector2i> doors,
        List<(Vector2i, Tile)> setTiles,
        ContentTileDefinition tileDef,
        ContentTileDefinition coreTileDef,
        Random random)
    {
        var rooms = dungeon.Rooms;
        if (candidate.Gap == 1)
        {
            // One tile in both walls: listed on one room only, so it gets one door.
            if (!doors.Contains(candidate.DoorA))
                rooms[pair.Item1].Entrances.Add(candidate.DoorA);
        }
        else
        {
            if (!doors.Contains(candidate.DoorA))
                rooms[candidate.RoomA].Entrances.Add(candidate.DoorA);

            if (!doors.Contains(candidate.DoorB))
                rooms[candidate.RoomB].Entrances.Add(candidate.DoorB);
        }

        doors.Add(candidate.DoorA);
        doors.Add(candidate.DoorB);
        dungeon.KsDoorTiles.Add(candidate.DoorA);
        dungeon.KsDoorTiles.Add(candidate.DoorB);

        var step = KsSides[candidate.SideIndex].ToIntVec();
        var inCore = dungeon.KsRegionOf(candidate.RoomA) == KsDungeonRegion.Core;

        for (var k = 1; k < candidate.Gap - 1; k++)
        {
            var passageTile = candidate.DoorA + step * k;
            setTiles.Add((passageTile, _tile.GetVariantTile(inCore ? coreTileDef : tileDef, random)));
            dungeon.CorridorTiles.Add(passageTile);

            if (inCore)
                dungeon.KsCore!.CoreCorridorTiles.Add(passageTile);
        }

        dungeon.KsConnections.Add(new KsDungeonConnection(
            KsDungeonConnectionKind.Link,
            candidate.RoomA,
            candidate.RoomB,
            candidate.DoorA,
            candidate.DoorB));
    }

    /// <summary>
    ///     Walks out from the middle of one side of <paramref name="roomA"/> and returns the link to the first room
    ///         met, if one can be made there.
    /// </summary>
    private bool KsTryGetLinkCandidate(
        KsRoomLinkDunGen gen,
        Dungeon dungeon,
        int roomA,
        int sideIndex,
        Dictionary<Vector2i, int> roomByTile,
        Dictionary<Vector2i, List<int>> exteriorRoomsByTile,
        HashSet<Vector2i> reservedTiles,
        out KsLinkCandidate candidate)
    {
        candidate = default;
        var side = KsSides[sideIndex];
        var step = side.ToIntVec();
        var room = dungeon.Rooms[roomA];
        var doorA = KsSideDoor(room, side);
        var (gap, roomB) = KsWalkToMetRoom(gen, roomByTile, doorA, step);

        // Nothing in reach, or rooms with no wall between them.
        if (gap < 1 || roomB == roomA)
            return false;

        var doorB = doorA + step * (gap - 1);

        // Links stay on one side of a core's edge, and connector rooms keep their two fixed doors only.
        if (!KsLinkStaysInRegion(dungeon, roomA, roomB, doorA, step, gap))
            return false;

        if (!room.Exterior.Contains(doorA) || !dungeon.Rooms[roomB].Exterior.Contains(doorB))
            return false;

        if (!KsLinkBordersOnlyItsRooms(doorA, step, gap, roomA, roomB, reservedTiles, exteriorRoomsByTile))
            return false;

        // Atlas rooms keep their side midpoints open; checked, not trusted. B is entered wherever the line meets it.
        if (!KsTileFree(doorA - step) || !KsTileFree(doorA + step * gap))
            return false;

        var aligned = doorB == KsSideDoor(dungeon.Rooms[roomB], side.GetOpposite());
        candidate = new KsLinkCandidate(gap, aligned, roomA, roomB, sideIndex, doorA, doorB);
        return true;
    }

    /// <summary>
    ///     Walks out from <paramref name="doorA"/> along <paramref name="step"/> to the first tile of a room: its gap and
    ///         index, or (-1, -1) if none lies within the generator's reach.
    /// </summary>
    private static (int Gap, int Room) KsWalkToMetRoom(KsRoomLinkDunGen gen, Dictionary<Vector2i, int> roomByTile, Vector2i doorA, Vector2i step)
    {
        for (var k = 0; k <= gen.MaxGap; k++)
        {
            if (roomByTile.TryGetValue(doorA + step * k, out var met))
                return (k, met);
        }

        return (-1, -1);
    }

    private static bool KsLinkBordersOnlyItsRooms(
        Vector2i doorA,
        Vector2i step,
        int gap,
        int roomA,
        int roomB,
        HashSet<Vector2i> reservedTiles,
        Dictionary<Vector2i, List<int>> exteriorRoomsByTile)
    {
        // Doors may only border the two rooms they join; the passage between them may border none.
        for (var k = 0; k < gap; k++)
        {
            var tile = doorA + step * k;

            if (reservedTiles.Contains(tile))
                return false;

            var isDoor = k == 0 || k == gap - 1;

            if (exteriorRoomsByTile.TryGetValue(tile, out var bordered))
            {
                if (!isDoor)
                    return false;

                foreach (var borderedRoom in bordered)
                {
                    if (borderedRoom != roomA && borderedRoom != roomB)
                        return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    ///     Whether <paramref name="door"/> can be a door of <paramref name="roomIndex"/>: an existing door there is
    ///         reused; otherwise the room's door rules must allow it (<see cref="KsDoorRuleAllows"/>), the room must
    ///         be under its door cap, and no other door may touch it (its flank windows would land on that door),
    ///         except <paramref name="partnerDoor"/> at the other end of the link.
    /// </summary>
    private static bool KsDoorFits(
        Dungeon dungeon,
        int roomIndex,
        Vector2i door,
        Vector2i partnerDoor,
        int maxDoors,
        HashSet<Vector2i> doors,
        List<Vector2i> roomDoors)
    {
        KsRoomDoors(dungeon, roomIndex, roomDoors);

        if (roomDoors.Contains(door))
            return true;

        if (!KsDoorRuleAllows(dungeon, roomIndex, door))
            return false;

        if (doors.Contains(door))
            return true;

        if (roomDoors.Count >= maxDoors)
            return false;

        foreach (var other in doors)
        {
            if (other != partnerDoor && KsTileMath.Chebyshev(other, door) <= 1)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Whether a link between two rooms keeps to one region of the dungeon: both rooms outside a core, or both in
    ///         it, never a connector or gate room or a room with fixed doors; every tile of the run in the core for core rooms, and none of it in or
    ///         touching the core for the rest. On a map with a belt (<see cref="Dungeon.KsSectors"/>) the same holds
    ///         for areas: both rooms in one, and every tile of the run in it, outside the core not touching another.
    /// </summary>
    private static bool KsLinkStaysInRegion(Dungeon dungeon, int roomA, int roomB, Vector2i doorA, Vector2i step, int gap)
    {
        // A room with fixed doors is entered from a corridor only, as a connector is.
        if (KsHasFixedDoors(dungeon, roomA) || KsHasFixedDoors(dungeon, roomB))
            return false;

        if (dungeon.KsCore is not { } core)
            return true;

        var region = dungeon.KsRegionOf(roomA);

        if (region is KsDungeonRegion.Connector or KsDungeonRegion.Gate || dungeon.KsRegionOf(roomB) != region)
            return false;

        if (dungeon.KsSectors is { } sectors)
            return KsLinkStaysInArea(dungeon, sectors, roomA, roomB, doorA, step, gap);

        for (var k = 0; k < gap; k++)
        {
            var depth = core.DepthOf(doorA + step * k);

            if (region == KsDungeonRegion.Core ? depth < 0 : depth >= -1)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     <see cref="KsLinkStaysInRegion"/> on a map with a belt: both rooms in one area, every tile of the run in it,
    ///         and outside the core none of them touching another area. Inside the core, its edge ring is as allowed as
    ///         it is without a belt.
    /// </summary>
    private static bool KsLinkStaysInArea(Dungeon dungeon, KsDungeonSectors sectors, int roomA, int roomB, Vector2i doorA, Vector2i step, int gap)
    {
        var area = dungeon.KsAreaOf(roomA);

        if (dungeon.KsAreaOf(roomB) != area)
            return false;

        for (var k = 0; k < gap; k++)
        {
            var tile = doorA + step * k;

            if (sectors.AreaAt(tile) != area)
                return false;

            if (area.Region != KsDungeonRegion.Core && sectors.DistanceToOtherArea(tile) <= 1)
                return false;
        }

        return true;
    }
}
