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
using Robust.Shared.Prototypes;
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
    [Dependency] private EntityQuery<KsRaidPowerGridComponent> _powerGridQuery = default!;
    [Dependency] private KsRaidPowerGridSystem _powerGridSystem = default!;

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityQuery<KsPowerSwitchComponent> _switchQuery = default!;

    /// <summary>
    ///     Whether the raid map's facility has power now.
    /// </summary>
    public bool IsPowered(EntityUid raidMapUid)
    {
        return _powerBusSystem.IsLive(raidMapUid);
    }

    /// <summary>
    ///     Switches the raid's plant from afar, as if by hand: a player can switch it back. Off is the generator's switch
    ///         alone. On is both the generator's and the injector's, and with a power grid every district's relay switch
    ///         and APC breaker too, whoever switched them off, so it undoes the switches and nothing else: a cut cable,
    ///         an unanchored or a destroyed machine stays as it is, and the bus stays dead. False if the map has no generator left to switch.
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
            raidMap.Comp.RemoteSwitchEnd = _gameTiming.CurTime + raidMap.Comp.RemoteSwitchWindow;
        }

        // With a grid, every district's chain too: on closes every strip's relay and breaker.
        _powerGridSystem.SwitchStrips(raidMap.Owner, on, generatorMoves: IsSwitchedOn(generatorUid) != on, raidMap.Comp.RemoteSwitchWindow);

        _powerSwitchSystem.SetOn(generatorUid, on);
        // After the switch, whose own event clears it. A generator already off is cut all the same.
        raidMap.Comp.CutRemotely = !on;

        if (injectorUid is { } injectorToSwitch)
            _powerSwitchSystem.SetOn(injectorToSwitch, true);

        return true;
    }

    /// <summary>
    ///     Whoever moves the generator's switch next, a player or a remote restore, ends a remote cut.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPowerSwitched(ref KsPowerSwitchedEvent args)
    {
        if (Transform(args.MachineUid).MapUid is { } raidMapUid &&
            _raidPowerQuery.TryComp(raidMapUid, out var powerComponent) &&
            powerComponent.Generator == args.MachineUid)
            powerComponent.CutRemotely = false;
    }

    private bool IsSwitchedOn(EntityUid uid)
    {
        return _switchQuery.TryComp(uid, out var switchComponent) && switchComponent.On;
    }

    [SubscribeLocalEvent]
    private void OnPowerBusChanged(ref KsPowerBusChangedEvent args)
    {
        // The plant's own bus only: a district relay's channel is not the raid's power.
        if (args.Channel != KsRaidDistricts.PlantChannel || !_raidMapQuery.TryComp(args.MapUid, out var raidMapComponent))
            return;

        var cause = KsRaidPowerChangeCause.Plant;
        if (_raidPowerQuery.TryComp(args.MapUid, out var raidPowerComponent))
        {
            if (!raidPowerComponent.HasBeenLive)
                cause = KsRaidPowerChangeCause.Opening;
            else if (KsRaidRemoteSwitch.Counts(raidPowerComponent.RemoteSwitch, raidPowerComponent.RemoteSwitchEnd, args.Live, _gameTiming.CurTime))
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

        if (!TryStandPlant(raidMap, grid, theme, power, tiles, reserved, random, out var plant, out failure))
            return false;

        WireFacility(raidMap, grid, theme, power, tiles, plant);
        return true;
    }

    /// <summary>
    ///     What standing the plant leaves for wiring the facility to it.
    /// </summary>
    private readonly record struct StoodPlant(KsRaidPowerComponent Component, Vector2i GeneratorTile, HashSet<Vector2i> CableTiles);

    /// <summary>
    ///     Picks the plant's room and spot and stands the plant there (with a grid, the core's strip too). False, with the
    ///         reason, if no room has space for it or the grid cannot be built.
    /// </summary>
    private bool TryStandPlant(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidPowerSettings power,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        System.Random random,
        out StoodPlant plant,
        [NotNullWhen(false)] out string? failure)
    {
        plant = default;
        failure = null;
        var rooms = GetPlantRooms(raidMap.Comp, random);
        var picked = power.Grid == null
            ? KsRaidSpotPicker.TryPick(raidMap.Comp, rooms, tiles, reserved, random, GetPlantSpotsAt, null, out var roomIndex, out var plantTiles)
            : _powerGridSystem.TryPickCoreSpot(raidMap.Comp, rooms, tiles, reserved, random, out roomIndex, out plantTiles);
        if (!picked)
        {
            failure = $"none of the {rooms.Count} rooms the power plant may go in has space for it";
            return false;
        }

        var raidPowerComponent = EnsureComp<KsRaidPowerComponent>(raidMap);
        raidPowerComponent.PlantRoom = roomIndex;
        raidPowerComponent.PlantTiles = [.. plantTiles];
        raidPowerComponent.RemoteSwitchWindow = power.RemoteSwitchWindow;

        HashSet<Vector2i> cableTiles;
        if (power.Grid == null)
            cableTiles = PlacePlant(raidPowerComponent, grid, power, plantTiles[0], plantTiles[1]);
        else if (!TryPlaceGridPlant(raidMap, raidPowerComponent, grid, theme, power, tiles, reserved, plantTiles, random, out cableTiles, out failure))
            return false;

        plant = new StoodPlant(raidPowerComponent, plantTiles[0], cableTiles);
        return true;
    }

    /// <summary>
    ///     With the plant stood: the feed, each district's cable, the airlocks' power, the cable that joins it all to the
    ///         plant's network, and the plant's hazard lights.
    /// </summary>
    private void WireFacility(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidPowerSettings power,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        StoodPlant plant)
    {
        var cableTiles = plant.CableTiles;

        // New low-voltage cable keeps clear of the district strips' isolated cable (none without a grid).
        var isolated = _powerGridQuery.TryComp(raidMap, out var powerGridComponent)
            ? powerGridComponent.IsolatedLowVoltageTiles
            : new HashSet<Vector2i>();
        var routable = new Dictionary<Vector2i, KsRaidTileFlags>(tiles);
        foreach (var tile in isolated)
        {
            routable.Remove(tile);
        }

        cableTiles.ExceptWith(isolated);
        Feed((raidMap.Owner, raidMap.Comp, plant.Component), grid, theme, power);

        // With a grid and the network joined, each district's cable is its own, fed by its own strip.
        var districtGrid = power.Grid != null && power.JoinNetwork ? powerGridComponent : null;
        if (districtGrid != null)
        {
            _powerGridSystem.AssignLowVoltageDistricts(districtGrid, tiles);
            SplitLowVoltage(grid, districtGrid, tiles, cableTiles);
        }

        ApplyDoorPower(raidMap.Comp, grid, routable, cableTiles, theme, power, districtGrid);

        // Last, so the doors' runs are joined too. Without a district grid the network is the plant's own, rooted at
        // its generator, and nothing is isolated.
        if (districtGrid != null)
            ConnectDistricts(grid, routable, cableTiles, districtGrid, power.Cable);
        else if (power.JoinNetwork)
            ConnectNetwork(grid, routable, cableTiles, plant.GeneratorTile, power.Cable, isolated);

        // After the feed, which would cut it off: the lights are bus loads of their own.
        if (power.HazardLight is { } hazardLight)
            MarkPlantDoors(raidMap, grid, tiles, hazardLight, plant.Component.PlantRoom);
    }

    /// <summary>
    ///     The plant's hazard lights: its room's doors marked by the gate standard, each a site of one tile
    ///         (<see cref="KsRaidHazardLightSystem.TryPlaceAtDoor"/>), a door the room opens on twice lit once.
    /// </summary>
    private void MarkPlantDoors(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        EntProtoId hazardLight,
        int plantRoom)
    {
        var lit = new HashSet<Vector2i>();
        foreach (var (door, _) in KsRaidTileSystem.GetRoomDoors(raidMap.Comp, raidMap.Comp.Rooms[plantRoom], tiles))
        {
            if (lit.Add(door))
                _hazardLightSystem.TryPlaceAtDoor(raidMap, grid, tiles, hazardLight, door);
        }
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
            }
            else
            {
                RemComp<ExtensionCableReceiverComponent>(uid);
                RemComp<ApcPowerReceiverBatteryComponent>(uid);
            }
        }
    }
}
