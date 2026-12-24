using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Procedural;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     Reads a freshly generated raid map and decides where things go on it: which rooms can be walked to, where
///         players are put in, where they get out, and how far by foot every tile is from the nearest way in. The
///         results go on <see cref="KsRaidMapComponent"/>; everything else reads them from there.
/// </summary>
/// <remarks>
///     Walking distance is a four-neighbour breadth-first search over passable tiles. Every random choice comes from
///         the <see cref="System.Random"/> passed in, and every candidate list is sorted first, so one seed gives one
///         layout.
/// </remarks>
public sealed partial class KsRaidLayoutSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<ClimbableComponent> _climbableQuery = default!;

    /// <summary>
    ///     Builds the layout of a generated raid map from the dungeon rooms on its facility grid and writes it to the
    ///         map's component. False, with the reason, when the map is not good enough to play on; the component is
    ///         left untouched.
    /// </summary>
    /// <param name="core">
    ///     The dungeon's structural core, its room indices into <paramref name="dungeonRooms"/>; null if it has none.
    ///         Its rooms are the deepest zone and its connector rooms the one before; nobody is put in there, and
    ///         nobody gets out there unless the theme allows it. The map fails unless every connector joins the
    ///         core to the rest, there are as many as its layer asks for, and the core is walked into only through them.
    /// </param>
    /// <param name="sectors">
    ///     The dungeon's belt, sectors and gates, its room indices into <paramref name="dungeonRooms"/>; null if it
    ///         has none. A theme with ring zones needs a quartered map and the other way round. The map fails unless
    ///         every gate joins its two areas, as many were built as the layer drew, and areas meet only through gate
    ///         and connector rooms. Each sector is given an outer zone at random, and insertions go only into the
    ///         outer ring, far enough by foot from the core (<see cref="KsRaidThemePrototype.MinCoreWalkRatio"/>).
    /// </param>
    /// <param name="extraInsertionRandom">The extra deploy points' own stream; null: none are picked.</param>
    public bool TryBuildLayout(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        KsRaidThemePrototype theme,
        System.Random random,
        [NotNullWhen(false)] out string? failure,
        KsDungeonCore? core = null,
        KsDungeonSectors? sectors = null,
        KsRaidDungeonRoomRecords? roomRecords = null,
        KsRaidSpecialRoomPlan? specialRoomPlan = null,
        System.Random? extraInsertionRandom = null)
    {
        var build = new KsRaidLayoutBuild
        {
            DungeonRooms = dungeonRooms,
            Theme = theme,
            Random = random,
            Core = core,
            Sectors = sectors,
            RoomRecords = roomRecords,
            SpecialRoomPlan = specialRoomPlan,
        };

        // The order is the seed contract: a step that draws from the random comes after every check that fails before it.
        if (!CheckThemeAgrees(build, out failure))
            return false;

        build.Tiles = ClassifyTiles(grid);

        if (!TryBuildRooms(build, out failure)
            || !TryGetSpecialRooms(theme, roomRecords, specialRoomPlan, build.RaidRoomOf, out build.SpecialRooms, out failure)
            || !CheckZoneRoomCount(build, out failure)
            || core != null && !CheckCore(core, dungeonRooms, build.Tiles, build.Component, build.Rooms, build.RaidRoomOf, build.Connectors, out failure)
            || sectors != null && core != null && !CheckSectors(sectors, core, dungeonRooms, build.Tiles, build.Rooms, build.RaidRoomOf, build.Component, build.Connectors, build.Gates, out failure)
            || !TryAssignRingZones(build, out failure))
            return false;

        CollectTilePools(build);
        build.FarEnough = GetFarEnoughRule(build);
        build.ExtractionPool.Sort(KsTileOrder.Compare);

        if (!TryPickInsertionPoints(build, out failure))
            return false;

        AssignRoomDistances(build);
        AssignDistanceZones(build);

        if (!TryPickExtractions(build, out failure))
            return false;

        WriteLayout(raidMap.Comp, build, extraInsertionRandom);
        return true;
    }

    /// <summary>
    ///     Whether the theme and the dungeon fit each other: the core it needs, its ring zones, and sectors on both or neither.
    /// </summary>
    private static bool CheckThemeAgrees(KsRaidLayoutBuild build, [NotNullWhen(false)] out string? failure)
    {
        if (build.Theme.RequireCore && build.Core == null)
        {
            failure = "the theme needs a structural core and the dungeon has none";
            return false;
        }

        if (build.Theme.GetRingZonesProblem(SectorCount) is { } ringProblem)
        {
            failure = ringProblem;
            return false;
        }

        if (build.RingZones != (build.Sectors is { Quartered: true }))
        {
            failure = build.RingZones
                ? "theme and preset disagree on sectors: the theme has ring zones and the map no sectors"
                : "theme and preset disagree on sectors: the map has sectors and the theme distance zones";
            return false;
        }

        failure = null;
        return true;
    }

    /// <summary>
    ///     The facility's walkable network and a raid room for each dungeon room in it.
    /// </summary>
    private bool TryBuildRooms(KsRaidLayoutBuild build, [NotNullWhen(false)] out string? failure)
    {
        // Rooms in the order the dungeon gave them; each tile belongs to the first room that claims it.
        var roomOfTile = new Dictionary<Vector2i, int>();
        for (var roomIndex = 0; roomIndex < build.DungeonRooms.Count; roomIndex++)
        {
            foreach (var tile in build.DungeonRooms[roomIndex].Tiles)
            {
                roomOfTile.TryAdd(tile, roomIndex);
            }
        }

        // The walkable network that links the most rooms is the facility; anything cut off from it is not played.
        build.Component = KsRaidTileGraph.FindLargestComponent(build.Tiles, build.DungeonRooms, roomOfTile, out var reachableRoomIndices);
        if (reachableRoomIndices.Count < build.Theme.MinReachableRooms)
        {
            failure = $"{reachableRoomIndices.Count} rooms can be walked between, the theme needs {build.Theme.MinReachableRooms}";
            return false;
        }

        var gateOfRoom = new Dictionary<int, KsDungeonGate>();
        if (build.Sectors != null)
        {
            foreach (var gate in build.Sectors.Gates)
            {
                gateOfRoom[gate.Room] = gate;
            }
        }

        foreach (var roomIndex in reachableRoomIndices)
        {
            var room = BuildRoom(build, gateOfRoom, roomOfTile, roomIndex);
            if (room.Tiles.Count == 0)
                continue;

            build.RaidRoomOf[roomIndex] = build.Rooms.Count;
            build.Rooms.Add(room);
        }

        if (build.RoomRecords != null)
            ApplyRoomRecords(build.Rooms, build.RaidRoomOf, build.RoomRecords);

        failure = null;
        return true;
    }

    /// <summary>
    ///     The raid room of one dungeon room: its role, ring and sector, and the walkable tiles of it, without doors, in tile
    ///         order.
    /// </summary>
    private static KsRaidRoom BuildRoom(
        KsRaidLayoutBuild build,
        Dictionary<int, KsDungeonGate> gateOfRoom,
        Dictionary<Vector2i, int> roomOfTile,
        int roomIndex)
    {
        var dungeonRoom = build.DungeonRooms[roomIndex];
        var room = new KsRaidRoom
        {
            Bounds = dungeonRoom.Bounds,
            Role = GetRole(build.Core, gateOfRoom, roomIndex),
            IsGenerator = build.Core?.GeneratorRoom == roomIndex,
        };

        if (build.Sectors != null)
            (room.Ring, room.Sector) = GetRingAndSector(build.Sectors, room.Role, gateOfRoom, roomIndex, dungeonRoom);

        foreach (var tile in dungeonRoom.Tiles)
        {
            if (build.Component.Contains(tile)
                && roomOfTile[tile] == roomIndex
                && (build.Tiles[tile] & KsTileWalkFlags.Door) == 0)
            {
                room.Tiles.Add(tile);
            }
        }

        room.Tiles.Sort(KsTileOrder.Compare);
        return room;
    }

    private static void WriteLayout(KsRaidMapComponent raidMapComponent, KsRaidLayoutBuild build, System.Random? extraInsertionRandom)
    {
        var deepestZone = 0;
        foreach (var room in build.Rooms)
        {
            deepestZone = Math.Max(deepestZone, room.Zone);
        }

        raidMapComponent.InsertionTiles = build.Insertions;
        raidMapComponent.ExtraInsertionTiles = PickExtraInsertions(build.Tiles, build.InsertionCandidates, build.AvoidedInsertionCandidates, build.FarEnough, build.Insertions, build.Connectors, build.Rooms, build.Theme.ExtraInsertionCount, extraInsertionRandom);
        raidMapComponent.ExtractionTiles = build.Extractions;
        raidMapComponent.RoomExitCount = build.RoomExits.Count;
        raidMapComponent.RetiredExitRooms = build.RetiredExitRooms;
        raidMapComponent.Distance = build.Distance;
        raidMapComponent.Rooms = build.Rooms;
        raidMapComponent.DeepestZone = deepestZone;
        raidMapComponent.CoreBounds = build.Core?.Bounds;
        raidMapComponent.Connectors = build.Connectors;
        raidMapComponent.GeneratorRoom = build.Core?.GeneratorRoom is { } generator && build.RaidRoomOf.TryGetValue(generator, out var generatorRoom)
            ? generatorRoom
            : null;
        raidMapComponent.BeltBounds = build.Sectors?.Belt;
        raidMapComponent.Gates = build.Gates;
        raidMapComponent.Sectors = build.RaidSectors;
        raidMapComponent.SpecialRooms = build.SpecialRooms;
    }

    private static KsRaidRoomRole GetRole(KsDungeonCore? core, Dictionary<int, KsDungeonGate> gateOfRoom, int roomIndex)
    {
        if (core == null)
            return KsRaidRoomRole.Outer;

        if (core.CoreRooms.Contains(roomIndex))
            return KsRaidRoomRole.Core;

        if (gateOfRoom.ContainsKey(roomIndex))
            return KsRaidRoomRole.Gate;

        return core.IsConnector(roomIndex) ? KsRaidRoomRole.Connector : KsRaidRoomRole.Outer;
    }

    /// <summary>
    ///     The ring and sector of a room of a map with a belt: core rooms the core; connectors and belt gates the belt;
    ///         bulkhead gates the outer ring and their lower-numbered sector; any other room where it stands.
    /// </summary>
    private static (KsRaidRing Ring, int Sector) GetRingAndSector(
        KsDungeonSectors sectors,
        KsRaidRoomRole role,
        Dictionary<int, KsDungeonGate> gateOfRoom,
        int roomIndex,
        DungeonRoom dungeonRoom)
    {
        switch (role)
        {
            case KsRaidRoomRole.Core:
                return (KsRaidRing.Core, -1);
            case KsRaidRoomRole.Connector:
                return (KsRaidRing.Belt, -1);
            case KsRaidRoomRole.Gate:
                var gate = gateOfRoom[roomIndex];
                return gate.Wall == KsGateWall.Belt ? (KsRaidRing.Belt, -1) : (KsRaidRing.Outer, gate.AreaA.Sector);
        }

        var area = sectors.AreaAt(dungeonRoom.Bounds.BottomLeft);
        return area.Region switch
        {
            KsDungeonRegion.Core => (KsRaidRing.Core, -1),
            KsDungeonRegion.Belt => (KsRaidRing.Belt, -1),
            _ => (KsRaidRing.Outer, area.Sector),
        };
    }

    /// <summary>
    ///     The raid map's record of a gate room of the dungeon, <paramref name="raidRoom"/> its index into the raid's
    ///         rooms: the sector is that of <see cref="KsDungeonGate.AreaA"/>, the area its door A opens on.
    /// </summary>
    internal static KsRaidGate ToRaidGate(int raidRoom, KsDungeonGate gate)
    {
        return new KsRaidGate(raidRoom, gate.Wall, gate.Bulkhead, gate.AreaA.Sector, gate.DoorA, gate.DoorB);
    }

    /// <summary>
    ///     Every non-empty tile of the grid, with what stands on it (<see cref="KsTileWalkability.Classify"/>).
    /// </summary>
    internal Dictionary<Vector2i, KsTileWalkFlags> ClassifyTiles(Entity<MapGridComponent> grid)
    {
        var queries = new KsTileWalkabilityQueries(_physicsQuery, _doorQuery, _climbableQuery);
        var tiles = new Dictionary<Vector2i, KsTileWalkFlags>();
        var tileEnumerator = _mapSystem.GetAllTiles(grid.Owner, grid.Comp);
        while (tileEnumerator.MoveNext(out var tileRef))
        {
            var anchored = _mapSystem.GetAnchoredEntities(grid.Owner, grid.Comp, tileRef.Value.GridIndices);
            tiles[tileRef.Value.GridIndices] = KsTileWalkability.Classify(anchored, queries);
        }

        return tiles;
    }
}
