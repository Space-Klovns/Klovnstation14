using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Power;
using Content.Server._KS14.Power.Bus;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Power;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Doors.Components;
using Content.Shared.Physics;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     The raid facility's power. While a raid map is made (<see cref="TryPower"/>), a plant is placed in its core: a
///         generator and the bus injector beside it, on a cable of their own that nothing else touches, so no atlas
///         APC or battery can stand in for it. The theme's feed is then put on the bus in powered zones and cut off
///         from all power everywhere else. Sabotage is the plant's: switch the generator or the injector off,
///         unanchor either, cut the cable, or destroy one; all but the last can be undone.
/// </summary>
/// <remarks>
///     Other areas hear of the power through <see cref="KsRaidPowerChangedEvent"/>, and switch it from afar with
///         <see cref="TrySwitchPower"/>, which works the generator's own switch, so a player can switch it back.
/// </remarks>
public sealed partial class KsRaidPowerSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityWhitelistSystem _entityWhitelistSystem = default!;
    [Dependency] private KsPowerBusSystem _powerBusSystem = default!;
    [Dependency] private KsPowerSwitchSystem _powerSwitchSystem = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<CableComponent> _cableQuery = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsRaidPowerComponent> _raidPowerQuery = default!;

    private static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    [Flags]
    private enum KsPlantTileFlags : byte
    {
        None = 0,

        /// <summary>
        ///     Nothing anchored on it that a standing mob would collide with.
        /// </summary>
        Free = 1 << 0,

        Door = 1 << 1,

        /// <summary>
        ///     Something anchored on it that stops a mob, other than a door: a wall, a machine.
        /// </summary>
        Blocked = 1 << 2,
    }

    /// <summary>
    ///     Whether the raid map's facility has power now.
    /// </summary>
    public bool IsPowered(EntityUid raidMapUid)
    {
        return _powerBusSystem.IsLive(raidMapUid);
    }

    /// <summary>
    ///     Switches the raid's generator on or off from afar, as if by hand: a player can switch it back. Does nothing
    ///         to a cut cable, an unanchored or switched-off injector or a destroyed plant, so switching on does not
    ///         undo sabotage. False if the map has no generator left to switch.
    /// </summary>
    public bool TrySwitchPower(Entity<KsRaidPowerComponent?> raidMap, bool on)
    {
        if (!_raidPowerQuery.Resolve(raidMap.Owner, ref raidMap.Comp, logMissing: false)
            || raidMap.Comp.Generator is not { } generatorUid
            || TerminatingOrDeleted(generatorUid))
        {
            return false;
        }

        _powerSwitchSystem.SetOn(generatorUid, on);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnPowerBusChanged(ref KsPowerBusChangedEvent args)
    {
        if (!_raidMapQuery.TryComp(args.MapUid, out var raidMapComponent))
            return;

        var ev = new KsRaidPowerChangedEvent(raidMapComponent.RuleUid, args.MapUid, args.Live);
        RaiseLocalEvent(ref ev);
    }

    /// <summary>
    ///     Gives a freshly laid-out raid map its power, as the theme says: the plant, then the feed. True with nothing
    ///         done for a theme without power. False, with the reason, if no room the plant may go in has space for
    ///         it; the map is then not fit to play.
    /// </summary>
    public bool TryPower(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random,
        [NotNullWhen(false)] out string? failure)
    {
        failure = null;
        if (theme.Power is not { } power)
            return true;

        var tiles = ClassifyTiles(grid);
        var reserved = new HashSet<Vector2i>(raidMap.Comp.InsertionTiles);
        reserved.UnionWith(raidMap.Comp.ExtractionTiles);

        var rooms = GetPlantRooms(raidMap.Comp, random);
        if (!TryPickPlantSpot(raidMap.Comp, rooms, tiles, reserved, random, out var roomIndex, out var generatorTile, out var injectorTile))
        {
            failure = $"none of the {rooms.Count} rooms the power plant may go in has two free tiles for it";
            return false;
        }

        var raidPowerComponent = EnsureComp<KsRaidPowerComponent>(raidMap);
        raidPowerComponent.PlantRoom = roomIndex;
        raidPowerComponent.PlantTiles = [generatorTile, injectorTile];

        IsolatePlant(grid, generatorTile, injectorTile);

        var generatorCoordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, generatorTile);
        var injectorCoordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, injectorTile);
        SpawnAtPosition(power.Cable, generatorCoordinates);
        SpawnAtPosition(power.Cable, injectorCoordinates);
        raidPowerComponent.Generator = SpawnAtPosition(power.Generator, generatorCoordinates);
        raidPowerComponent.Injector = SpawnAtPosition(power.Injector, injectorCoordinates);

        Feed((raidMap.Owner, raidMap.Comp, raidPowerComponent), grid, theme, power);
        return true;
    }

    /// <summary>
    ///     Where the plant may go, in the order tried: the core's generator room, then its other rooms in random order;
    ///         on a map without a core, the rooms of the deepest zone. Indices into the map's rooms.
    /// </summary>
    private static List<int> GetPlantRooms(KsRaidMapComponent raidMapComponent, System.Random random)
    {
        var rooms = new List<int>();
        var hasCore = raidMapComponent.Rooms.Exists(room => room.Role == KsRaidRoomRole.Core);
        for (var index = 0; index < raidMapComponent.Rooms.Count; index++)
        {
            var room = raidMapComponent.Rooms[index];
            if (index != raidMapComponent.GeneratorRoom
                && (hasCore ? room.Role == KsRaidRoomRole.Core : room.Zone == raidMapComponent.DeepestZone))
            {
                rooms.Add(index);
            }
        }

        // The layout's room order is fixed for a seed; the shuffle is the plant's own stream.
        for (var i = rooms.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (rooms[i], rooms[j]) = (rooms[j], rooms[i]);
        }

        if (raidMapComponent.GeneratorRoom is { } generatorRoom)
            rooms.Insert(0, generatorRoom);

        return rooms;
    }

    /// <summary>
    ///     Two orthogonally adjacent free tiles of one room, neither reserved nor beside a door, whose taking leaves the
    ///         rest of the room as walkable from its doors as it was. Against a wall if any room allows it, so the
    ///         middle stays open.
    /// </summary>
    private static bool TryPickPlantSpot(
        KsRaidMapComponent raidMapComponent,
        List<int> rooms,
        Dictionary<Vector2i, KsPlantTileFlags> tiles,
        HashSet<Vector2i> reserved,
        System.Random random,
        out int roomIndex,
        out Vector2i generatorTile,
        out Vector2i injectorTile)
    {
        foreach (var againstWall in new[] { true, false })
        {
            foreach (var index in rooms)
            {
                var room = raidMapComponent.Rooms[index];
                var roomTiles = new HashSet<Vector2i>(room.Tiles);

                bool Usable(Vector2i tile)
                {
                    if (!roomTiles.Contains(tile) || reserved.Contains(tile) || (Flags(tiles, tile) & KsPlantTileFlags.Free) == 0)
                        return false;

                    var touchesWall = false;
                    foreach (var offset in Neighbours)
                    {
                        var neighbour = tile + offset;
                        var flags = Flags(tiles, neighbour);
                        if ((flags & KsPlantTileFlags.Door) != 0)
                            return false;

                        touchesWall |= !roomTiles.Contains(neighbour) && (flags & KsPlantTileFlags.Blocked) != 0;
                    }

                    return !againstWall || touchesWall;
                }

                var reachable = ReachableFromDoors(roomTiles, tiles, null, null);
                var spots = new List<(Vector2i, Vector2i)>();
                foreach (var tile in room.Tiles)
                {
                    foreach (var offset in new[] { new Vector2i(1, 0), new Vector2i(0, 1) })
                    {
                        var other = tile + offset;
                        if (!Usable(tile) || !Usable(other))
                            continue;

                        // Nothing but the two tiles themselves is lost to the doors.
                        var lost = (reachable.Contains(tile) ? 1 : 0) + (reachable.Contains(other) ? 1 : 0);
                        if (ReachableFromDoors(roomTiles, tiles, tile, other).Count >= reachable.Count - lost)
                            spots.Add((tile, other));
                    }
                }

                if (spots.Count == 0)
                    continue;

                (generatorTile, injectorTile) = spots[random.Next(spots.Count)];
                roomIndex = index;
                return true;
            }
        }

        roomIndex = -1;
        generatorTile = injectorTile = default;
        return false;
    }

    /// <summary>
    ///     The free tiles of a room that can be walked to from its doors (or, for a room without one, from any of its
    ///         free tiles), leaving out <paramref name="firstTaken"/> and <paramref name="secondTaken"/>.
    /// </summary>
    private static HashSet<Vector2i> ReachableFromDoors(
        HashSet<Vector2i> roomTiles,
        Dictionary<Vector2i, KsPlantTileFlags> tiles,
        Vector2i? firstTaken,
        Vector2i? secondTaken)
    {
        bool Open(Vector2i tile) => roomTiles.Contains(tile)
                                    && tile != firstTaken
                                    && tile != secondTaken
                                    && (Flags(tiles, tile) & KsPlantTileFlags.Free) != 0;

        var reached = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        foreach (var tile in roomTiles)
        {
            if (!Open(tile))
                continue;

            foreach (var offset in Neighbours)
            {
                if ((Flags(tiles, tile + offset) & KsPlantTileFlags.Door) != 0 && reached.Add(tile))
                    queue.Enqueue(tile);
            }
        }

        if (queue.Count == 0)
        {
            foreach (var tile in roomTiles)
            {
                if (!Open(tile))
                    continue;

                reached.Add(tile);
                queue.Enqueue(tile);
                break;
            }
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (Open(next) && reached.Add(next))
                    queue.Enqueue(next);
            }
        }

        return reached;
    }

    /// <summary>
    ///     Removes every low-voltage cable on the plant's tiles and those beside them, so the plant's own two cables
    ///         join nothing else: cables join only their four neighbours, and the injector takes power only from its
    ///         own tile.
    /// </summary>
    private void IsolatePlant(Entity<MapGridComponent> grid, Vector2i generatorTile, Vector2i injectorTile)
    {
        var area = new HashSet<Vector2i> { generatorTile, injectorTile };
        foreach (var offset in Neighbours)
        {
            area.Add(generatorTile + offset);
            area.Add(injectorTile + offset);
        }

        var cables = new List<EntityUid>();
        foreach (var tile in area)
        {
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (_cableQuery.TryComp(anchoredUid, out var cableComponent) && cableComponent.CableType == CableType.Apc)
                    cables.Add(anchoredUid.Value);
            }
        }

        foreach (var cableUid in cables)
        {
            Del(cableUid);
        }
    }

    /// <summary>
    ///     Puts what matches the theme's feed on the bus where its zone is powered, and cuts it off from all power
    ///         everywhere else.
    /// </summary>
    private void Feed(
        Entity<KsRaidMapComponent, KsRaidPowerComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidPowerSettings power)
    {
        if (power.Feed == null)
            return;

        var zoneOfTile = GetZoneOfTiles(raidMap.Comp1, grid);

        var matches = new List<(EntityUid Uid, Vector2i Tile)>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            var transformComponent = Transform(childUid);
            if (!transformComponent.Anchored
                || childUid == raidMap.Comp2.Generator
                || childUid == raidMap.Comp2.Injector
                || !_entityWhitelistSystem.IsValid(power.Feed, childUid))
            {
                continue;
            }

            matches.Add((childUid, _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates)));
        }

        foreach (var (uid, tile) in matches)
        {
            if (zoneOfTile.TryGetValue(tile, out var zone) && theme.Zones[zone].Powered)
            {
                EnsureComp<KsPowerBusLoadComponent>(uid);
                raidMap.Comp2.FedCount++;
            }
            else
            {
                RemComp<ExtensionCableReceiverComponent>(uid);
                RemComp<ApcPowerReceiverBatteryComponent>(uid);
                raidMap.Comp2.CutOffCount++;
            }
        }
    }

    /// <summary>
    ///     The zone of every tile of the facility: a room's tiles are its zone, the core's square is the deepest, and
    ///         everything else (corridors, walls) takes the zone of the room it is nearest by steps over the grid.
    /// </summary>
    private Dictionary<Vector2i, int> GetZoneOfTiles(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid)
    {
        var gridTiles = new HashSet<Vector2i>();
        var tileEnumerator = _mapSystem.GetAllTiles(grid.Owner, grid.Comp);
        while (tileEnumerator.MoveNext(out var tileRef))
        {
            gridTiles.Add(tileRef.Value.GridIndices);
        }

        var zoneOfTile = new Dictionary<Vector2i, int>();
        if (raidMapComponent.CoreBounds is { } coreBounds)
        {
            foreach (var tile in gridTiles)
            {
                if (coreBounds.Contains(tile))
                    zoneOfTile[tile] = raidMapComponent.DeepestZone;
            }
        }

        var queue = new Queue<Vector2i>();
        foreach (var room in raidMapComponent.Rooms)
        {
            foreach (var tile in room.Tiles)
            {
                if (zoneOfTile.TryAdd(tile, room.Zone))
                    queue.Enqueue(tile);
            }
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (gridTiles.Contains(next) && zoneOfTile.TryAdd(next, zoneOfTile[tile]))
                    queue.Enqueue(next);
            }
        }

        return zoneOfTile;
    }

    private Dictionary<Vector2i, KsPlantTileFlags> ClassifyTiles(Entity<MapGridComponent> grid)
    {
        const int mobMask = (int) CollisionGroup.MobMask;
        const int mobLayer = (int) CollisionGroup.MobLayer;

        var tiles = new Dictionary<Vector2i, KsPlantTileFlags>();
        var tileEnumerator = _mapSystem.GetAllTiles(grid.Owner, grid.Comp);
        while (tileEnumerator.MoveNext(out var tileRef))
        {
            var flags = KsPlantTileFlags.Free;
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tileRef.Value.GridIndices);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (!_physicsQuery.TryComp(anchoredUid, out var physicsComponent) || !physicsComponent.CanCollide || !physicsComponent.Hard)
                    continue;

                if ((physicsComponent.CollisionLayer & mobMask) != 0 || (physicsComponent.CollisionMask & mobLayer) != 0)
                    flags &= ~KsPlantTileFlags.Free;

                if (_doorQuery.HasComp(anchoredUid))
                    flags |= KsPlantTileFlags.Door;
                else if ((physicsComponent.CollisionLayer & mobMask) != 0)
                    flags |= KsPlantTileFlags.Blocked;
            }

            tiles[tileRef.Value.GridIndices] = flags;
        }

        return tiles;
    }

    /// <summary>
    ///     A tile off the grid is solid: nothing stands there and nothing walks there.
    /// </summary>
    private static KsPlantTileFlags Flags(Dictionary<Vector2i, KsPlantTileFlags> tiles, Vector2i tile)
    {
        return tiles.TryGetValue(tile, out var flags) ? flags : KsPlantTileFlags.Blocked;
    }
}
