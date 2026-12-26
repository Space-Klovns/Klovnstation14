using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server._KS14.Extraction.Generation;

public sealed partial class KsRaidLayoutSystem
{
    /// <summary>
    ///     The sectored map's guarantees: every gate room that can be walked to was reached by corridors at both its
    ///         doors; the belt and every sector with rooms can be walked into, through at least one belt gate and one
    ///         gate across each bulkhead that the layer drew any for; and the rooms of one area (the core, the belt, a sector) reach those of another only
    ///         through a gate or connector room. Fills <paramref name="gates"/> with the gates that can be walked to.
    /// </summary>
    private static bool CheckSectors(
        KsDungeonSectors sectors,
        KsDungeonCore core,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        List<KsRaidRoom> rooms,
        Dictionary<int, int> raidRoomOf,
        HashSet<Vector2i> component,
        List<KsRaidConnector> connectors,
        List<KsRaidGate> gates,
        [NotNullWhen(false)] out string? failure)
    {
        if (!TryCollectGates(sectors, raidRoomOf, component, gates, out failure)
            || !CheckAreasWalked(sectors, core, dungeonRooms, raidRoomOf, out failure)
            || !CheckPlannedGatesWalkable(sectors, gates, out failure))
            return false;

        var blocked = new HashSet<Vector2i>();
        foreach (var gate in sectors.Gates)
        {
            AddRoomAndDoors(blocked, dungeonRooms[gate.Room].Tiles, gate.DoorA, gate.DoorB);
        }

        foreach (var connector in connectors)
        {
            AddRoomAndDoors(blocked, rooms[connector.Room].Tiles, connector.OuterDoor, connector.InnerDoor);
        }

        return CheckAreasMeetOnlyThroughGates(tiles, rooms, blocked, out failure);
    }

    /// <summary>
    ///     Shuts a gate or connector room for a flood check: its tiles and both its doors.
    /// </summary>
    private static void AddRoomAndDoors(HashSet<Vector2i> blocked, IEnumerable<Vector2i> roomTiles, Vector2i firstDoor, Vector2i secondDoor)
    {
        blocked.UnionWith(roomTiles);
        blocked.Add(firstDoor);
        blocked.Add(secondDoor);
    }

    /// <summary>
    ///     Fills <paramref name="gates"/> with the gates that can be walked to. False at the first of them that does not
    ///         join its two areas.
    /// </summary>
    private static bool TryCollectGates(
        KsDungeonSectors sectors,
        Dictionary<int, int> raidRoomOf,
        HashSet<Vector2i> component,
        List<KsRaidGate> gates,
        [NotNullWhen(false)] out string? failure)
    {
        foreach (var gate in sectors.Gates)
        {
            // A gate in a piece of the facility cut off from the rest is not played, like the rest of that piece.
            if (!raidRoomOf.TryGetValue(gate.Room, out var raidRoom))
                continue;

            var problem = !gate.Joined ? "no corridor reached both its doors"
                : !component.Contains(gate.DoorA) ? $"its door {gate.DoorA} cannot be walked to"
                : !component.Contains(gate.DoorB) ? $"its door {gate.DoorB} cannot be walked to"
                : null;

            if (problem != null)
            {
                failure = $"gate room {gate.Room} ({gate.Prototype}) does not join {gate.AreaA} to {gate.AreaB}: {problem}";
                return false;
            }

            gates.Add(ToRaidGate(raidRoom, gate));
        }

        failure = null;
        return true;
    }

    /// <summary>
    ///     Every sector and the belt the dungeon put rooms in can be walked into; some rooms may be cut off with what is
    ///         not played.
    /// </summary>
    private static bool CheckAreasWalked(
        KsDungeonSectors sectors,
        KsDungeonCore core,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        Dictionary<int, int> raidRoomOf,
        [NotNullWhen(false)] out string? failure)
    {
        var sectorBuilt = new bool[SectorCount];
        var sectorWalked = new bool[SectorCount];
        bool beltBuilt = false, beltWalked = false;
        var gateRooms = new HashSet<int>();
        foreach (var gate in sectors.Gates)
        {
            gateRooms.Add(gate.Room);
        }

        for (var roomIndex = 0; roomIndex < dungeonRooms.Count; roomIndex++)
        {
            if (gateRooms.Contains(roomIndex) || core.IsConnector(roomIndex) || core.CoreRooms.Contains(roomIndex))
                continue;

            var walked = raidRoomOf.ContainsKey(roomIndex);
            var area = sectors.AreaAt(dungeonRooms[roomIndex].Bounds.BottomLeft);
            if (area.Region == KsDungeonRegion.Belt)
            {
                beltBuilt = true;
                beltWalked |= walked;
            }
            else if (area.Region == KsDungeonRegion.Outer && area.Sector >= 0 && area.Sector < SectorCount)
            {
                sectorBuilt[area.Sector] = true;
                sectorWalked[area.Sector] |= walked;
            }
        }

        if (beltBuilt && !beltWalked)
        {
            failure = "no room of the belt can be walked to";
            return false;
        }

        for (var sector = 0; sector < SectorCount; sector++)
        {
            if (sectorBuilt[sector] && !sectorWalked[sector])
            {
                failure = $"no room of sector {sector} can be walked to";
                return false;
            }
        }

        failure = null;
        return true;
    }

    /// <summary>
    ///     Where the layer drew belt gates, or gates across a bulkhead, at least one of them is among the walkable
    ///         <paramref name="gates"/>: the dungeon may have built fewer than it drew (the angle rule).
    /// </summary>
    private static bool CheckPlannedGatesWalkable(
        KsDungeonSectors sectors,
        List<KsRaidGate> gates,
        [NotNullWhen(false)] out string? failure)
    {
        if (sectors.PlannedBeltGates > 0 && !gates.Exists(gate => gate.Wall == KsGateWall.Belt))
        {
            failure = $"no belt gate can be walked through, of the {sectors.PlannedBeltGates} drawn";
            return false;
        }

        for (var bulkhead = 0; bulkhead < SectorCount; bulkhead++)
        {
            if (sectors.PlannedBulkheadGates[bulkhead] > 0
                && !gates.Exists(gate => gate.Wall != KsGateWall.Belt && gate.Bulkhead == bulkhead))
            {
                failure = $"no gate across bulkhead {bulkhead} can be walked through, of the {sectors.PlannedBulkheadGates[bulkhead]} drawn";
                return false;
            }
        }

        failure = null;
        return true;
    }

    /// <summary>
    ///     With the gates and connectors (<paramref name="blocked"/>) shut, no room of one area reaches a room of another.
    /// </summary>
    private static bool CheckAreasMeetOnlyThroughGates(
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        List<KsRaidRoom> rooms,
        HashSet<Vector2i> blocked,
        [NotNullWhen(false)] out string? failure)
    {
        // Each room's area; gates and connectors are blocked, so never reached.
        var raidRoomOfTile = new Dictionary<Vector2i, int>();
        var areaOfRoom = new KsDungeonArea[rooms.Count];
        for (var index = 0; index < rooms.Count; index++)
        {
            var room = rooms[index];
            areaOfRoom[index] = room.Ring switch
            {
                KsRaidRing.Core => KsDungeonArea.Core,
                KsRaidRing.Belt => KsDungeonArea.Belt,
                _ => new KsDungeonArea(KsDungeonRegion.Outer, room.Sector),
            };

            foreach (var tile in room.Tiles)
            {
                raidRoomOfTile.TryAdd(tile, index);
            }
        }

        // One fill from each room tile not yet walked, with the gates and connectors shut: it meets one area only.
        var visited = new HashSet<Vector2i>();
        for (var index = 0; index < rooms.Count; index++)
        {
            var room = rooms[index];
            if (room.Role is KsRaidRoomRole.Gate or KsRaidRoomRole.Connector)
                continue;

            var area = areaOfRoom[index];
            foreach (var start in room.Tiles)
            {
                if (blocked.Contains(start) || visited.Contains(start))
                    continue;

                var reached = KsRaidReach.FirstReached(
                    [start],
                    next => !blocked.Contains(next) && KsRaidTileGraph.IsPassable(tiles, next),
                    tile => raidRoomOfTile.TryGetValue(tile, out var reachedRoom) && areaOfRoom[reachedRoom] != area,
                    visited,
                    tiles.Count);
                if (reached is not { } leak)
                    continue;

                failure = $"{area} reaches {areaOfRoom[raidRoomOfTile[leak]]} other than through a gate, at {leak}";
                return false;
            }
        }

        failure = null;
        return true;
    }

    /// <summary>
    ///     The core's guarantees: some core room can be walked to; every connector room's corridors reached both its
    ///         doors, and they can be walked to; there are as many as the core's layer asks for at least; and nothing
    ///         outside reaches the core without passing through a connector room. Fills <paramref name="connectors"/>.
    /// </summary>
    private static bool CheckCore(
        KsDungeonCore core,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        HashSet<Vector2i> component,
        List<KsRaidRoom> rooms,
        Dictionary<int, int> raidRoomOf,
        List<KsRaidConnector> connectors,
        [NotNullWhen(false)] out string? failure)
    {
        if (!rooms.Exists(room => room.Role == KsRaidRoomRole.Core))
        {
            failure = "no room of the core can be walked to";
            return false;
        }

        var blocked = new HashSet<Vector2i>();
        return TryCollectConnectors(core, dungeonRooms, component, raidRoomOf, connectors, blocked, out failure)
               && CheckCoreSealed(core, dungeonRooms, tiles, rooms, blocked, out failure);
    }

    /// <summary>
    ///     Fills <paramref name="connectors"/> and shuts each in <paramref name="blocked"/>. False if one does not join
    ///         the core to the rest, or there are fewer than the core's layer asks for.
    /// </summary>
    private static bool TryCollectConnectors(
        KsDungeonCore core,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        HashSet<Vector2i> component,
        Dictionary<int, int> raidRoomOf,
        List<KsRaidConnector> connectors,
        HashSet<Vector2i> blocked,
        [NotNullWhen(false)] out string? failure)
    {
        // Every connector room joins both sides: one that does not is a dead end with a walled door, never played.
        foreach (var connector in core.Connectors)
        {
            AddRoomAndDoors(blocked, dungeonRooms[connector.Room].Tiles, connector.OuterDoor, connector.InnerDoor);

            if (!connector.Joined
                || !raidRoomOf.TryGetValue(connector.Room, out var raidRoom)
                || !component.Contains(connector.OuterDoor)
                || !component.Contains(connector.InnerDoor))
            {
                failure = $"connector room {connector.Room} ({connector.Prototype}) does not join the core to the rest";
                return false;
            }

            connectors.Add(new KsRaidConnector(raidRoom, connector.OuterDoor, connector.InnerDoor));
        }

        if (connectors.Count == 0 || connectors.Count < core.MinConnectors)
        {
            failure = $"{connectors.Count} connector rooms join the core to the rest, its layer asks for at least {core.MinConnectors}";
            return false;
        }

        failure = null;
        return true;
    }

    /// <summary>
    ///     With the connectors (<paramref name="blocked"/>) shut, no outer room reaches the core.
    /// </summary>
    private static bool CheckCoreSealed(
        KsDungeonCore core,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        List<KsRaidRoom> rooms,
        HashSet<Vector2i> blocked,
        [NotNullWhen(false)] out string? failure)
    {
        // Everything inside: the core's rooms and corridors.
        var coreTiles = new HashSet<Vector2i>(core.CoreCorridorTiles);
        foreach (var roomIndex in core.CoreRooms)
        {
            coreTiles.UnionWith(dungeonRooms[roomIndex].Tiles);
        }

        // Walk from every outer room with the connectors shut.
        var outerTiles = new List<Vector2i>();
        foreach (var room in rooms)
        {
            if (room.Role != KsRaidRoomRole.Outer)
                continue;

            foreach (var tile in room.Tiles)
            {
                if (!blocked.Contains(tile))
                    outerTiles.Add(tile);
            }
        }

        var leaked = KsRaidReach.FirstReached(
            outerTiles,
            next => !blocked.Contains(next) && KsRaidTileGraph.IsPassable(tiles, next),
            coreTiles.Contains,
            new HashSet<Vector2i>(),
            tiles.Count);
        if (leaked is { } leakTile)
        {
            failure = $"the core can be reached around the connectors, at {leakTile}";
            return false;
        }

        failure = null;
        return true;
    }
}
