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

    private static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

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
        build.Component = FindLargestComponent(build.Tiles, build.DungeonRooms, roomOfTile, out var reachableRoomIndices);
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

    /// <summary>
    ///     Whether there are enough rooms to fill the distance zones. Ring zones go by sector, and a kind may be in no sector
    ///         at all.
    /// </summary>
    private static bool CheckZoneRoomCount(KsRaidLayoutBuild build, [NotNullWhen(false)] out string? failure)
    {
        var outerRoomCount = build.Rooms.FindAll(room => room.Role == KsRaidRoomRole.Outer).Count;
        if (!build.RingZones && outerRoomCount < build.OuterZoneCount)
        {
            failure = $"{outerRoomCount} rooms outside any core can be walked to, fewer than the {build.OuterZoneCount} zones they fill";
            return false;
        }

        failure = null;
        return true;
    }

    /// <summary>
    ///     Ring zones: each sector a kind, at random; the rest by ring. Nothing on a map without them.
    /// </summary>
    private static bool TryAssignRingZones(KsRaidLayoutBuild build, [NotNullWhen(false)] out string? failure)
    {
        failure = null;
        if (!build.RingZones)
            return true;

        // Drawn before the dungeon where the theme's special rooms hang on it: the same stream, the same draws.
        int[] zoneOfSector;
        if (build.SpecialRoomPlan?.ZoneOfSector is { } drawn)
            zoneOfSector = drawn;
        else if (!TryDrawSectorZones(build.Theme, build.Random, out zoneOfSector, out failure))
            return false;

        AssignRingZones(build.Rooms, build.Theme, zoneOfSector, build.RaidSectors);
        return true;
    }

    /// <summary>
    ///     The free room tiles insertions and extractions may be picked from.
    /// </summary>
    private static void CollectTilePools(KsRaidLayoutBuild build)
    {
        // Nobody is put into the core, its connectors or a gate; extraction points stay out of them unless the theme
        // says, and never stand in a gate. On a sectored map nobody is put into the belt either, nor into a sector
        // whose kind avoids it while another will take them.
        foreach (var room in build.Rooms)
        {
            if (room.Role == KsRaidRoomRole.Gate || !KsRaidTileSystem.RoomTakes(room, KsRaidRoomPart.Points))
                continue;

            var isOuter = room.Role == KsRaidRoomRole.Outer;
            if (!isOuter && !build.Theme.AllowCoreExtraction)
                continue;

            var insertable = isOuter && (!build.RingZones || room.Ring == KsRaidRing.Outer);
            var avoided = build.RingZones && build.Theme.Zones[room.Zone].AvoidInsertions;
            var candidates = !insertable ? null : avoided ? build.AvoidedInsertionCandidates : build.InsertionCandidates;

            foreach (var tile in room.Tiles)
            {
                if ((build.Tiles[tile] & KsTileWalkFlags.Free) == 0)
                    continue;

                build.ExtractionPool.Add(tile);
                candidates?.Add(tile);
            }
        }
    }

    /// <summary>
    ///     Far enough by foot from the core: every way in is a walk round to a connector, never a straight run. Null where the
    ///         theme asks for no such thing.
    /// </summary>
    private static Predicate<Vector2i>? GetFarEnoughRule(KsRaidLayoutBuild build)
    {
        var ratio = build.Theme.MinCoreWalkRatio;
        if (!build.RingZones || ratio <= 0f || build.Core is not { } core)
            return null;

        var coreWalk = WalkingDistance(build.Tiles, build.Connectors.ConvertAll(connector => connector.InnerDoor));
        var coreBounds = core.Bounds;
        return tile => coreWalk.TryGetValue(tile, out var walk) && walk >= ratio * DistanceToBox(tile, coreBounds);
    }

    private static bool TryPickInsertionPoints(KsRaidLayoutBuild build, [NotNullWhen(false)] out string? failure)
    {
        var theme = build.Theme;
        if (PickInsertions(build.Tiles, build.InsertionCandidates, build.AvoidedInsertionCandidates, build.FarEnough, theme.InsertionCount, build.Random) is not { } insertions)
        {
            failure = build.FarEnough != null
                ? $"too few free outer-ring room tiles walk at least {theme.MinCoreWalkRatio} times their distance to the core, for {theme.InsertionCount} insertions"
                : $"too few free room tiles for {theme.InsertionCount} insertions";
            return false;
        }

        build.Insertions = insertions;
        failure = null;
        return true;
    }

    /// <summary>
    ///     Walking distance from the insertions, per tile and, the nearest of its tiles, per room.
    /// </summary>
    private static void AssignRoomDistances(KsRaidLayoutBuild build)
    {
        build.Distance = WalkingDistance(build.Tiles, build.Insertions);

        foreach (var room in build.Rooms)
        {
            room.Distance = int.MaxValue;
            foreach (var tile in room.Tiles)
            {
                room.Distance = Math.Min(room.Distance, build.Distance[tile]);
            }
        }
    }

    /// <summary>
    ///     Zones by distance from the insertions, the core and what leads into it the deepest ones. Ring zones were assigned
    ///         by ring and sector already.
    /// </summary>
    private static void AssignDistanceZones(KsRaidLayoutBuild build)
    {
        if (build.RingZones)
            return;

        var theme = build.Theme;
        if (build.Core == null)
        {
            AssignZones(build.Rooms, theme);
            return;
        }

        AssignZones(build.Rooms.FindAll(room => room.Role == KsRaidRoomRole.Outer), theme, build.OuterZoneCount);

        foreach (var room in build.Rooms)
        {
            if (room.Role == KsRaidRoomRole.Core)
                room.Zone = Math.Max(theme.Zones.Count - 1, 0);
            else if (room.Role is KsRaidRoomRole.Connector or KsRaidRoomRole.Gate)
                room.Zone = Math.Max(theme.Zones.Count - 2, 0);
        }
    }

    /// <summary>
    ///     The extraction points: the exits that are rooms stand on their rooms; the rest are picked spread out from those.
    /// </summary>
    private static bool TryPickExtractions(KsRaidLayoutBuild build, [NotNullWhen(false)] out string? failure)
    {
        var theme = build.Theme;
        var extractionCandidates = new List<Vector2i>();
        foreach (var tile in build.ExtractionPool)
        {
            if (build.Distance[tile] >= theme.MinExtractionDistance)
                extractionCandidates.Add(tile);
        }

        build.RoomExits = PickExitRoomTiles(theme, build.SpecialRoomPlan, build.RoomRecords, build.RaidRoomOf, build.Rooms, build.Distance, out build.RetiredExitRooms);
        var roomExits = build.RoomExits;

        if (extractionCandidates.Count < theme.ExtractionCount - roomExits.Count)
        {
            failure = $"{extractionCandidates.Count} free room tiles at least {theme.MinExtractionDistance} steps from an insertion, for {theme.ExtractionCount - roomExits.Count} extractions";
            return false;
        }

        build.Extractions = PickSpreadOut(
            build.Tiles,
            extractionCandidates,
            theme.ExtractionCount,
            build.Random,
            alreadyPicked: roomExits.Count > 0 ? roomExits : null);

        failure = null;
        return true;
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

    /// <summary>
    ///     The structural core of whichever dungeon has one, its room indices shifted to index every dungeon's rooms
    ///         one after another, as the layout is given them. Null if none has a core.
    /// </summary>
    public static KsDungeonCore? FlattenCore(List<Dungeon> dungeons)
    {
        var offset = 0;
        foreach (var dungeon in dungeons)
        {
            if (dungeon.KsCore is { } core)
            {
                var flattened = new KsDungeonCore
                {
                    Bounds = core.Bounds,
                    Layout = core.Layout,
                    MinConnectors = core.MinConnectors,
                    GeneratorRoom = core.GeneratorRoom + offset,
                };

                foreach (var roomIndex in core.CoreRooms)
                {
                    flattened.CoreRooms.Add(roomIndex + offset);
                }

                foreach (var connector in core.Connectors)
                {
                    flattened.Connectors.Add(connector with { Room = connector.Room + offset });
                }

                flattened.CoreCorridorTiles.UnionWith(core.CoreCorridorTiles);
                return flattened;
            }

            offset += dungeon.Rooms.Count;
        }

        return null;
    }

    /// <summary>
    ///     The belt, sectors and gates of whichever dungeon has them, their room indices shifted as in
    ///         <see cref="FlattenCore"/>. Null if none has them.
    /// </summary>
    public static KsDungeonSectors? FlattenSectors(List<Dungeon> dungeons)
    {
        var offset = 0;
        foreach (var dungeon in dungeons)
        {
            if (dungeon.KsSectors is { } sectors)
            {
                var flattened = new KsDungeonSectors
                {
                    Core = sectors.Core,
                    Belt = sectors.Belt,
                    Centre = sectors.Centre,
                    Quartered = sectors.Quartered,
                    PlannedBeltGates = sectors.PlannedBeltGates,
                };

                Array.Copy(sectors.PlannedBulkheadGates, flattened.PlannedBulkheadGates, flattened.PlannedBulkheadGates.Length);

                foreach (var gate in sectors.Gates)
                {
                    flattened.Gates.Add(gate with { Room = gate.Room + offset });
                }

                return flattened;
            }

            offset += dungeon.Rooms.Count;
        }

        return null;
    }

    public const int SectorCount = 4;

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
    ///     Draws the kind of each sector from the theme's outer zones: first every zone's
    ///         <see cref="KsRaidZone.MinSectors"/>, each in a free sector at random, then the rest by
    ///         <see cref="KsRaidZone.SectorWeight"/> among the zones short of their <see cref="KsRaidZone.MaxSectors"/>.
    ///         <paramref name="zoneOfSector"/> is indexed by sector.
    /// </summary>
    internal static bool TryDrawSectorZones(
        KsRaidThemePrototype theme,
        System.Random random,
        out int[] zoneOfSector,
        [NotNullWhen(false)] out string? failure)
    {
        zoneOfSector = new int[SectorCount];
        Array.Fill(zoneOfSector, -1);
        var sectorsOfZone = new int[theme.Zones.Count];

        var freeSectors = new List<int>();
        for (var sector = 0; sector < SectorCount; sector++)
        {
            freeSectors.Add(sector);
        }

        for (var zone = 0; zone < theme.Zones.Count; zone++)
        {
            if (theme.Zones[zone].Ring != KsRaidRing.Outer)
                continue;

            for (var count = 0; count < theme.Zones[zone].MinSectors; count++)
            {
                if (freeSectors.Count == 0)
                {
                    failure = $"theme {theme.ID}'s outer zones ask for more than {SectorCount} sectors";
                    return false;
                }

                var pick = random.Next(freeSectors.Count);
                zoneOfSector[freeSectors[pick]] = zone;
                freeSectors.RemoveAt(pick);
                sectorsOfZone[zone]++;
            }
        }

        foreach (var sector in freeSectors)
        {
            var totalWeight = 0f;
            for (var zone = 0; zone < theme.Zones.Count; zone++)
            {
                if (CanTakeSector(theme.Zones[zone], sectorsOfZone[zone]))
                    totalWeight += theme.Zones[zone].SectorWeight;
            }

            if (totalWeight <= 0f)
            {
                failure = $"theme {theme.ID} has no outer zone left for sector {sector}";
                return false;
            }

            var roll = (float) random.NextDouble() * totalWeight;
            var chosen = -1;
            for (var zone = 0; zone < theme.Zones.Count; zone++)
            {
                if (!CanTakeSector(theme.Zones[zone], sectorsOfZone[zone]))
                    continue;

                chosen = zone;
                roll -= theme.Zones[zone].SectorWeight;
                if (roll < 0f)
                    break;
            }

            zoneOfSector[sector] = chosen;
            sectorsOfZone[chosen]++;
        }

        failure = null;
        return true;
    }

    private static bool CanTakeSector(KsRaidZone zone, int sectors)
    {
        return zone.Ring == KsRaidRing.Outer && zone.SectorWeight > 0f && sectors < zone.MaxSectors;
    }

    /// <summary>
    ///     Puts every room in its ring's zone, an outer-ring room in its sector's, and lists each sector's rooms in
    ///         <paramref name="raidSectors"/>.
    /// </summary>
    private static void AssignRingZones(List<KsRaidRoom> rooms, KsRaidThemePrototype theme, int[] zoneOfSector, List<KsRaidSector> raidSectors)
    {
        var beltZone = theme.Zones.FindIndex(zone => zone.Ring == KsRaidRing.Belt);
        var coreZone = theme.Zones.FindIndex(zone => zone.Ring == KsRaidRing.Core);

        foreach (var zone in zoneOfSector)
        {
            raidSectors.Add(new KsRaidSector { Zone = zone });
        }

        for (var index = 0; index < rooms.Count; index++)
        {
            var room = rooms[index];
            switch (room.Ring)
            {
                case KsRaidRing.Core:
                    room.Zone = coreZone;
                    break;
                case KsRaidRing.Belt:
                    room.Zone = beltZone;
                    break;
                default:
                    // Every outer-ring tile of a quartered map is in a sector.
                    room.Zone = zoneOfSector[room.Sector];
                    if (room.Role != KsRaidRoomRole.Gate)
                        raidSectors[room.Sector].Rooms.Add(index);
                    break;
            }
        }
    }

    /// <summary>
    ///     Straight-line distance from a tile's centre to the nearest point of a box of tiles (exclusive of its right
    ///         and top); 0 inside it.
    /// </summary>
    private static float DistanceToBox(Vector2i tile, Box2i box)
    {
        var x = tile.X + 0.5f;
        var y = tile.Y + 0.5f;
        var dx = Math.Max(Math.Max(box.Left - x, x - box.Right), 0f);
        var dy = Math.Max(Math.Max(box.Bottom - y, y - box.Top), 0f);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    ///     Puts each room in a zone by its <see cref="KsRaidRoom.Distance"/>, as a fraction of the farthest room's: the
    ///         first zone whose <see cref="KsRaidZone.MaxDistanceFraction"/> covers it, the last one otherwise. Then
    ///         no zone is left empty: where one would be, the boundary next to it moves by as few rooms as it takes,
    ///         keeping every nearer room in a zone no deeper than every farther one. Needs at least as many rooms as
    ///         zones.
    /// </summary>
    public static void AssignZones(List<KsRaidRoom> rooms, KsRaidThemePrototype theme)
    {
        AssignZones(rooms, theme, theme.Zones.Count);
    }

    /// <summary>
    ///     <see cref="AssignZones(List{KsRaidRoom}, KsRaidThemePrototype)"/> over the theme's first
    ///         <paramref name="zoneCount"/> zones only, the last of them catching the rest.
    /// </summary>
    public static void AssignZones(List<KsRaidRoom> rooms, KsRaidThemePrototype theme, int zoneCount)
    {
        zoneCount = Math.Min(zoneCount, theme.Zones.Count);
        if (zoneCount == 0 || rooms.Count < zoneCount)
        {
            foreach (var room in rooms)
            {
                room.Zone = zoneCount == 0 ? 0 : GetZone(theme, room.Distance, MaxRoomDistance(rooms), zoneCount);
            }

            return;
        }

        // Nearest first; rooms as far as each other keep the layout's order, so one seed gives one result.
        var order = new List<int>(rooms.Count);
        for (var index = 0; index < rooms.Count; index++)
        {
            order.Add(index);
        }

        order.Sort((first, second) =>
        {
            var byDistance = rooms[first].Distance.CompareTo(rooms[second].Distance);
            return byDistance != 0 ? byDistance : first.CompareTo(second);
        });

        // firstOfZone[zone]: position in that order of the zone's first room. Zones by distance never decrease
        // along it, so counting the rooms of nearer zones gives it.
        var farthest = MaxRoomDistance(rooms);
        var firstOfZone = new int[zoneCount + 1];
        foreach (var index in order)
        {
            var zone = GetZone(theme, rooms[index].Distance, farthest, zoneCount);
            for (var deeper = zone + 1; deeper <= zoneCount; deeper++)
            {
                firstOfZone[deeper]++;
            }
        }

        // Each zone starts at least one room after the one before it and leaves at least one room for each zone
        // after it.
        firstOfZone[0] = 0;
        firstOfZone[zoneCount] = rooms.Count;
        for (var zone = 1; zone < zoneCount; zone++)
        {
            firstOfZone[zone] = Math.Clamp(firstOfZone[zone], firstOfZone[zone - 1] + 1, rooms.Count - (zoneCount - zone));
        }

        for (var zone = 0; zone < zoneCount; zone++)
        {
            for (var position = firstOfZone[zone]; position < firstOfZone[zone + 1]; position++)
            {
                rooms[order[position]].Zone = zone;
            }
        }
    }

    /// <summary>
    ///     The first zone whose <see cref="KsRaidZone.MaxDistanceFraction"/> of <paramref name="farthest"/> covers the
    ///         distance; the last one otherwise.
    /// </summary>
    public static int GetZone(KsRaidThemePrototype theme, int distance, int farthest)
    {
        return GetZone(theme, distance, farthest, theme.Zones.Count);
    }

    private static int GetZone(KsRaidThemePrototype theme, int distance, int farthest, int zoneCount)
    {
        for (var zone = 0; zone < zoneCount; zone++)
        {
            if (distance <= theme.Zones[zone].MaxDistanceFraction * farthest)
                return zone;
        }

        return Math.Max(0, zoneCount - 1);
    }

    private static int MaxRoomDistance(List<KsRaidRoom> rooms)
    {
        var farthest = 0;
        foreach (var room in rooms)
        {
            farthest = Math.Max(farthest, room.Distance);
        }

        return farthest;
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

    /// <summary>
    ///     Splits the passable tiles into walkable networks and returns the one that touches the most rooms, with
    ///         the indices of those rooms in ascending order.
    /// </summary>
    // Not KsRaidReach: this fill runs to the end of every component, collecting its tiles and rooms, with no early exit.
    private static HashSet<Vector2i> FindLargestComponent(
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        Dictionary<Vector2i, int> roomOfTile,
        out List<int> roomIndices)
    {
        var visited = new HashSet<Vector2i>();
        var best = new HashSet<Vector2i>();
        roomIndices = new List<int>();

        for (var roomIndex = 0; roomIndex < dungeonRooms.Count; roomIndex++)
        {
            var roomTiles = new List<Vector2i>(dungeonRooms[roomIndex].Tiles);
            roomTiles.Sort(KsTileOrder.Compare);

            foreach (var start in roomTiles)
            {
                if (visited.Contains(start) || !IsPassable(tiles, start))
                    continue;

                var component = new HashSet<Vector2i>();
                var touched = new SortedSet<int>();
                var queue = new Queue<Vector2i>();
                queue.Enqueue(start);
                visited.Add(start);

                while (queue.TryDequeue(out var tile))
                {
                    component.Add(tile);
                    if (roomOfTile.TryGetValue(tile, out var touchedRoom))
                        touched.Add(touchedRoom);

                    foreach (var offset in Neighbours)
                    {
                        var next = tile + offset;
                        if (IsPassable(tiles, next) && visited.Add(next))
                            queue.Enqueue(next);
                    }
                }

                if (touched.Count <= roomIndices.Count)
                    continue;

                best = component;
                roomIndices = new List<int>(touched);
            }
        }

        return best;
    }

    /// <summary>
    ///     The insertions, spread out: from the <paramref name="preferred"/> tiles while they last, then from the
    ///         <paramref name="avoided"/> ones (sectors that avoid insertions while another will take them), both only
    ///         where <paramref name="farEnough"/> allows. Null if both together are too few for <paramref name="count"/>.
    ///         With <paramref name="alreadyPicked"/>, <paramref name="count"/> more spread out from those, which lead the list.
    /// </summary>
    internal static List<Vector2i>? PickInsertions(
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        List<Vector2i> preferred,
        List<Vector2i> avoided,
        Predicate<Vector2i>? farEnough,
        int count,
        System.Random random,
        List<Vector2i>? alreadyPicked = null)
    {
        if (farEnough != null)
        {
            preferred = preferred.FindAll(farEnough);
            avoided = avoided.FindAll(farEnough);
        }

        preferred.Sort(KsTileOrder.Compare);
        avoided.Sort(KsTileOrder.Compare);
        if (preferred.Count + avoided.Count < count)
            return null;

        var total = count + (alreadyPicked?.Count ?? 0);
        var picked = PickSpreadOut(tiles, preferred, total - count + Math.Min(count, preferred.Count), random, alreadyPicked);
        return picked.Count < total ? PickSpreadOut(tiles, avoided, total, random, alreadyPicked: picked) : picked;
    }

    /// <summary>
    ///     Farthest-point sampling: the first pick is random, each next one is the candidate farthest by foot from
    ///         those already picked (ties broken at random). With <paramref name="alreadyPicked"/>, goes on from those
    ///         (kept, first in the list) up to <paramref name="count"/> in all.
    /// </summary>
    private static List<Vector2i> PickSpreadOut(
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        List<Vector2i> candidates,
        int count,
        System.Random random,
        List<Vector2i>? alreadyPicked = null)
    {
        var picked = alreadyPicked != null ? new List<Vector2i>(alreadyPicked) : new List<Vector2i>();
        if (count <= picked.Count || candidates.Count == 0)
            return picked;

        if (picked.Count == 0)
            picked.Add(candidates[random.Next(candidates.Count)]);

        var farthest = new List<Vector2i>();
        while (picked.Count < count)
        {
            var distance = WalkingDistance(tiles, picked);
            var best = -1;
            farthest.Clear();

            foreach (var candidate in candidates)
            {
                // Every candidate is in the same network as the picks, so each has a distance.
                var candidateDistance = distance[candidate];
                if (candidateDistance < best)
                    continue;

                if (candidateDistance > best)
                {
                    best = candidateDistance;
                    farthest.Clear();
                }

                farthest.Add(candidate);
            }

            picked.Add(farthest[random.Next(farthest.Count)]);
        }

        return picked;
    }

    /// <summary>
    ///     Steps by foot from the nearest source, for every passable tile that can be walked to from one.
    /// </summary>
    private static Dictionary<Vector2i, int> WalkingDistance(Dictionary<Vector2i, KsTileWalkFlags> tiles, List<Vector2i> sources)
    {
        return KsRaidReach.WalkingDistance(sources, tile => IsPassable(tiles, tile), tiles.Count);
    }

    private static bool IsPassable(Dictionary<Vector2i, KsTileWalkFlags> tiles, Vector2i tile)
    {
        return tiles.TryGetValue(tile, out var flags) && KsTileWalkability.IsPassable(flags);
    }
}
