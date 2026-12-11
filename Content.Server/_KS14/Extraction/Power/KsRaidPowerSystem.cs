using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Power;
using Content.Server._KS14.Power.Bus;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Power;
using Content.Shared._KS14.Power;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     The raid facility's power. While a raid map is made (<see cref="TryPower"/>), a plant is placed in its core: a
///         generator and the bus injector beside it, on a cable of their own that nothing else touches, so no atlas
///         APC or battery can stand in for it; or, with <see cref="KsRaidPowerSettings.JoinNetwork"/>, on the
///         low-voltage network as its only source (<c>KsRaidPowerSystem.Cabling.cs</c>). The theme's feed is then put
///         on the bus in powered zones and cut off from all power everywhere else, and each zone's airlocks powered as
///         it says. Sabotage is the plant's: switch the generator or the injector off, unanchor either, cut the cable,
///         or destroy one; all but the last can be undone.
/// </summary>
/// <remarks>
///     Other areas hear of the power through <see cref="KsRaidPowerChangedEvent"/>, and switch it from afar with
///         <see cref="TrySwitchPower"/>, which works the plant's own switches (off: the generator's; on: both), so a player
///         can switch it back.
/// </remarks>
public sealed partial class KsRaidPowerSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private EntityWhitelistSystem _entityWhitelistSystem = default!;
    [Dependency] private KsPowerBusSystem _powerBusSystem = default!;
    [Dependency] private KsPowerSwitchSystem _powerSwitchSystem = default!;
    [Dependency] private EntityQuery<CableComponent> _cableQuery = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private KsRaidReservations _raidReservations = default!;
    [Dependency] private KsRaidHazardLightSystem _hazardLightSystem = default!;
    [Dependency] private EntityQuery<KsRaidPowerComponent> _raidPowerQuery = default!;

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityQuery<KsPowerSwitchComponent> _switchQuery = default!;

    /// <summary>
    ///     How long after a remote switch the bus coming round still counts as the switch's doing: the power network
    ///         takes a few ticks to settle.
    /// </summary>
    private static readonly TimeSpan RemoteSwitchWindow = TimeSpan.FromSeconds(1);

    private static readonly Vector2i[] Neighbours = KsRaidTileSystem.Neighbours;

    /// <summary>
    ///     Whether the raid map's facility has power now.
    /// </summary>
    public bool IsPowered(EntityUid raidMapUid)
    {
        return _powerBusSystem.IsLive(raidMapUid);
    }

    /// <summary>
    ///     Switches the raid's plant from afar, as if by hand: a player can switch it back. Off is the generator's switch
    ///         alone. On is both the generator's and the injector's, whoever switched them off, so it undoes the
    ///         switches and nothing else: a cut cable, an unanchored or a destroyed machine stays as it is, and the bus
    ///         stays dead. False if the map has no generator left to switch.
    /// </summary>
    public bool TrySwitchPower(Entity<KsRaidPowerComponent?> raidMap, bool on)
    {
        if (!_raidPowerQuery.Resolve(raidMap.Owner, ref raidMap.Comp, logMissing: false)
            || raidMap.Comp.Generator is not { } generatorUid
            || TerminatingOrDeleted(generatorUid))
        {
            return false;
        }

        var injectorUid = on && raidMap.Comp.Injector is { } plantInjectorUid && !TerminatingOrDeleted(plantInjectorUid)
            ? plantInjectorUid
            : (EntityUid?) null;

        // A switch the bus is already at, or that moves no switch, changes nothing, and must not mark the next change
        // as this one.
        var movesASwitch = IsSwitchedOn(generatorUid) != on || (injectorUid != null && !IsSwitchedOn(injectorUid.Value));
        if (IsPowered(raidMap.Owner) != on && movesASwitch)
        {
            raidMap.Comp.RemoteSwitch = on;
            raidMap.Comp.RemoteSwitchEnd = _gameTiming.CurTime + RemoteSwitchWindow;
        }

        _powerSwitchSystem.SetOn(generatorUid, on);
        if (injectorUid is { } injectorToSwitch)
            _powerSwitchSystem.SetOn(injectorToSwitch, true);

        return true;
    }

    private bool IsSwitchedOn(EntityUid uid)
    {
        return _switchQuery.TryComp(uid, out var switchComponent) && switchComponent.On;
    }

    [SubscribeLocalEvent]
    private void OnPowerBusChanged(ref KsPowerBusChangedEvent args)
    {
        // The plant's own bus only: a district relay's channel is not the raid's power.
        if (args.Channel != 0 || !_raidMapQuery.TryComp(args.MapUid, out var raidMapComponent))
            return;

        var cause = KsRaidPowerChangeCause.Plant;
        if (_raidPowerQuery.TryComp(args.MapUid, out var raidPowerComponent))
        {
            if (!raidPowerComponent.HasBeenLive)
                cause = KsRaidPowerChangeCause.Opening;
            else if (raidPowerComponent.RemoteSwitch == args.Live && _gameTiming.CurTime <= raidPowerComponent.RemoteSwitchEnd)
                cause = KsRaidPowerChangeCause.Remote;

            raidPowerComponent.HasBeenLive |= args.Live;
            raidPowerComponent.RemoteSwitch = null;
        }

        var ev = new KsRaidPowerChangedEvent(raidMapComponent.RuleUid, args.MapUid, args.Live, cause);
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

        var tiles = _raidTileSystem.ClassifyTiles(grid);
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

        if (!power.JoinNetwork)
            IsolatePlant(grid, generatorTile, injectorTile);

        var cableTiles = GetLowVoltageCableTiles(grid);
        LayCable(grid, cableTiles, generatorTile, power.Cable);
        LayCable(grid, cableTiles, injectorTile, power.Cable);
        var generatorUid = SpawnAtPosition(power.Generator, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, generatorTile));
        raidPowerComponent.Generator = generatorUid;
        raidPowerComponent.Injector = SpawnAtPosition(power.Injector, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, injectorTile));

        if (power.JoinNetwork)
            SilenceRivalSources(grid, generatorUid);

        Feed((raidMap.Owner, raidMap.Comp, raidPowerComponent), grid, theme, power);
        ApplyDoorPower(raidMap.Comp, grid, tiles, cableTiles, theme, power);

        // Last, so the doors' runs are joined too.
        if (power.JoinNetwork)
            ConnectPlant(grid, tiles, cableTiles, generatorTile, power.Cable);

        // After the feed, which would cut it off: the light is a bus load of its own.
        if (power.HazardLight is { } hazardLight)
            _hazardLightSystem.TryPlace(raidMap, grid, tiles, hazardLight, generatorTile);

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
                && KsRaidTileSystem.RoomTakes(room, KsRaidRoomPart.Hazards)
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
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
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
                    if (!roomTiles.Contains(tile) || reserved.Contains(tile) || (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) == 0)
                        return false;

                    var touchesWall = false;
                    foreach (var offset in Neighbours)
                    {
                        var neighbour = tile + offset;
                        var flags = KsRaidTileSystem.GetFlags(tiles, neighbour);
                        if ((flags & KsRaidTileFlags.Door) != 0)
                            return false;

                        touchesWall |= !roomTiles.Contains(neighbour) && (flags & KsRaidTileFlags.Blocked) != 0;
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
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i? firstTaken,
        Vector2i? secondTaken)
    {
        bool Open(Vector2i tile) => roomTiles.Contains(tile)
                                    && tile != firstTaken
                                    && tile != secondTaken
                                    && (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) != 0;

        var reached = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        foreach (var tile in roomTiles)
        {
            if (!Open(tile))
                continue;

            foreach (var offset in Neighbours)
            {
                if ((KsRaidTileSystem.GetFlags(tiles, tile + offset) & KsRaidTileFlags.Door) != 0 && reached.Add(tile))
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

        var zoneOfTile = _raidTileSystem.GetZoneOfTiles(raidMap.Comp1, grid);

        var matches = new List<(EntityUid Uid, Vector2i Tile)>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            var transformComponent = Transform(childUid);
            if (!transformComponent.Anchored
                || childUid == raidMap.Comp2.Generator
                || childUid == raidMap.Comp2.Injector
                || HasComp<KsPowerBusLoadComponent>(childUid)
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
}
