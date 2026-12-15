using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.Power.Components;
using Content.Server.Power.Nodes;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Power;
using Content.Shared._KS14.Procedural;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     The plant on the facility's low-voltage network (<see cref="KsRaidPowerSettings.JoinNetwork"/>), and what powers
///         each zone's airlocks (<see cref="KsRaidZone.DoorPower"/>). Nothing here draws from the plant's random stream.
/// </summary>
public sealed partial class KsRaidPowerSystem
{
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private EntityQuery<ApcComponent> _apcQuery = default!;
    [Dependency] private EntityQuery<PowerSupplierComponent> _supplierQuery = default!;
    [Dependency] private EntityQuery<PowerNetworkBatteryComponent> _networkBatteryQuery = default!;
    [Dependency] private EntityQuery<ExtensionCableReceiverComponent> _extensionReceiverQuery = default!;
    [Dependency] private EntityQuery<NodeContainerComponent> _nodeContainerQuery = default!;
    [Dependency] private NodeGroupSystem _nodeGroupSystem = default!;

    /// <summary>
    ///     Every tile of the grid holding a low-voltage cable.
    /// </summary>
    private HashSet<Vector2i> GetLowVoltageCableTiles(Entity<MapGridComponent> grid)
    {
        var cableTiles = new HashSet<Vector2i>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            var transformComponent = Transform(childUid);
            if (transformComponent.Anchored
                && _cableQuery.TryComp(childUid, out var cableComponent)
                && cableComponent.CableType == CableType.Apc)
            {
                cableTiles.Add(_mapSystem.TileIndicesFor(grid, transformComponent.Coordinates));
            }
        }

        return cableTiles;
    }

    /// <summary>
    ///     Lays <paramref name="cable"/> on <paramref name="tile"/> unless a low-voltage cable is there already. True if
    ///         it laid one.
    /// </summary>
    private bool LayCable(Entity<MapGridComponent> grid, HashSet<Vector2i> cableTiles, Vector2i tile, EntProtoId cable)
    {
        if (!cableTiles.Add(tile))
            return false;

        SpawnAtPosition(cable, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile));
        return true;
    }

    /// <summary>
    ///     Leaves the plant's generator the low-voltage network's only source: every APC on the grid is deleted (a
    ///         drained one is not enough, as a player can throw its breaker and bring its battery back), and every other
    ///         low-voltage supplier is disabled.
    /// </summary>
    private void SilenceRivalSources(Entity<MapGridComponent> grid, EntityUid generatorUid)
    {
        var apcs = new List<EntityUid>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            if (_apcQuery.HasComp(childUid))
            {
                apcs.Add(childUid);
                continue;
            }

            if (childUid != generatorUid
                && _supplierQuery.TryComp(childUid, out var supplierComponent)
                && supplierComponent.Voltage == Voltage.Apc)
            {
                supplierComponent.Enabled = false;
            }
        }

        foreach (var apcUid in apcs)
        {
            Del(apcUid);
        }
    }

    /// <summary>
    ///     Joins every low-voltage cable on the grid (or, with <paramref name="within"/>, every one on tiles it accepts, laying none
    ///         beside a cable it does not) to the network of the cable on <paramref name="rootTile"/> (the plant's
    ///         generator, or a district strip's root), one network at a time, nearest first:
    ///         AutoCabling joins the atlas into one network, but later stages (breaches) can cut it into several, and a
    ///         cable terminal keeps two touching cables apart. A cable on an island a breach left in the void, which no
    ///         floor joins to the rest, stays apart. What is joined is the engine's own answer: the node groups
    ///         after an update, not a model of them. Cable on <paramref name="isolated"/> tiles (a district strip's own) is
    ///         left alone. Each join is the cheapest run of new cable
    ///         (<see cref="KsRaidCableRouter.TryFindRun"/>) from the root's network to a cable outside it.
    /// </summary>
    private void ConnectNetwork(
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> cableTiles,
        Vector2i rootTile,
        EntProtoId cable,
        HashSet<Vector2i> isolated,
        Func<Vector2i, bool>? within = null)
    {
        var cutEdges = GetTerminalCutEdges(grid);
        var scope = within == null ? tiles : tiles.Where(pair => within(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);

        var wallDistances = KsRaidCableRouter.GetWallDistances(scope);

        // Every pass lays cable on at least one tile without any, so this ends.
        while (true)
        {
            _nodeGroupSystem.ForceUpdate();
            var (joined, apart) = GetLowVoltageNetworkSplit(grid, rootTile, isolated, within);
            if (apart.Count == 0)
                return;

            // No run at all: what is left stands on floor nothing joins to the rest (an island a breach left in the
            // void), which no cable can reach.
            var routable = within == null ? scope : GetUnneighbouredTiles(scope, cableTiles, within);
            if (!KsRaidCableRouter.TryFindRun(routable, apart, joined, cutEdges, out var path, wallDistances: wallDistances))
            {
                Log.Info($"Raid power left {apart.Count} low-voltage cable tiles on floor cut off from the root's on {ToPrettyString(grid)}.");
                return;
            }

            var laid = 0;
            foreach (var tile in path)
            {
                laid += LayCable(grid, cableTiles, tile, cable) ? 1 : 0;
            }

            if (laid == 0)
            {
                Log.Error($"Raid power could not join {apart.Count} low-voltage cable tiles to the root's network on {ToPrettyString(grid)}.");
                return;
            }
        }
    }

    /// <summary>
    ///     The tiles of the grid's low-voltage cables on the same node group as the one on
    ///         <paramref name="rootTile"/>, and the tiles of those on any other. Node groups are read as they
    ///         stand, so update them first.
    /// </summary>
    private (HashSet<Vector2i> Joined, HashSet<Vector2i> Apart) GetLowVoltageNetworkSplit(
        Entity<MapGridComponent> grid,
        Vector2i rootTile,
        HashSet<Vector2i> isolated,
        Func<Vector2i, bool>? within)
    {
        var groupOfTile = new Dictionary<Vector2i, INodeGroup?>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            var transformComponent = Transform(childUid);
            if (transformComponent.Anchored
                && _cableQuery.TryComp(childUid, out var cableComponent)
                && cableComponent.CableType == CableType.Apc
                && _nodeContainerQuery.TryComp(childUid, out var nodeContainerComponent))
            {
                var tile = _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates);
                if (isolated.Contains(tile) || within != null && !within(tile))
                    continue;

                var node = nodeContainerComponent.Nodes.Values.FirstOrDefault(node => node is CableNode);
                groupOfTile[tile] = node?.NodeGroup;
            }
        }

        var rootGroup = groupOfTile.GetValueOrDefault(rootTile);
        var joined = new HashSet<Vector2i>();
        var apart = new HashSet<Vector2i>();
        foreach (var (tile, group) in groupOfTile)
        {
            (group != null && group == rootGroup ? joined : apart).Add(tile);
        }

        return (joined, apart);
    }

    /// <summary>
    ///     The pairs of touching tiles whose cables never connect: a cable terminal cuts the step from its own tile to
    ///         the one it faces, both ways (<see cref="CableNode.GetReachableNodes"/>). Each pair is held both ways round.
    /// </summary>
    private HashSet<(Vector2i, Vector2i)> GetTerminalCutEdges(Entity<MapGridComponent> grid)
    {
        var cutEdges = new HashSet<(Vector2i, Vector2i)>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            var transformComponent = Transform(childUid);
            if (!transformComponent.Anchored
                || !_nodeContainerQuery.TryComp(childUid, out var nodeContainerComponent)
                || !nodeContainerComponent.Nodes.Values.Any(node => node is CableTerminalNode))
            {
                continue;
            }

            var tile = _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates);
            var faced = tile + transformComponent.LocalRotation.GetCardinalDir().ToIntVec();
            cutEdges.Add((tile, faced));
            cutEdges.Add((faced, tile));
        }

        return cutEdges;
    }

    /// <summary>
    ///     Powers each airlock as its zone's <see cref="KsRaidZone.DoorPower"/> says. A door belongs to the zone of a
    ///         room it opens into, or, opening into none, to the zone of its tile. With the plant on the network, a
    ///         <see cref="KsRaidDoorPower.Plant"/> door that no cable reaches is cabled to the nearest cable, in
    ///         <see cref="KsTileOrder"/>, so each run can end on the one before; <see cref="ConnectNetwork"/>, run after,
    ///         joins whatever these runs end on to the plant's network, so they need not know what is joined.
    /// </summary>
    private void ApplyDoorPower(
        KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> cableTiles,
        KsRaidThemePrototype theme,
        KsRaidPowerSettings power,
        KsRaidPowerGridComponent? gridComponent)
    {
        if (!theme.Zones.Exists(zone => zone.DoorPower != KsRaidDoorPower.Unchanged))
            return;

        var plantDoors = new List<(EntityUid Uid, Vector2i Tile)>();
        foreach (var (doorUid, tile, doorPower) in GetDoorPowers(raidMapComponent, grid, theme))
        {
            if (doorPower == KsRaidDoorPower.Always)
                _powerReceiverSystem.SetNeedsPower(doorUid, false);
            else if (doorPower == KsRaidDoorPower.Plant)
                plantDoors.Add((doorUid, tile));
        }

        if (!power.JoinNetwork)
            return;

        plantDoors.Sort((first, second) => KsTileOrder.Compare(first.Tile, second.Tile));
        var wallDistances = KsRaidCableRouter.GetWallDistances(tiles);
        foreach (var (doorUid, tile) in plantDoors)
        {
            if (!_extensionReceiverQuery.TryComp(doorUid, out var receiverComponent) || receiverComponent.Provider != null)
                continue;

            if (gridComponent == null)
                LayDoorRun(grid, tiles, cableTiles, cableTiles, tile, power.Cable, wallDistances);
            else
                LayDistrictDoorRun(grid, tiles, cableTiles, gridComponent, tile, power.Cable, wallDistances);
        }
    }

    private void LayDoorRun(
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> cableTiles,
        HashSet<Vector2i> targets,
        Vector2i tile,
        EntProtoId cable,
        Dictionary<Vector2i, int> wallDistances)
    {
        if (!KsRaidCableRouter.TryFindRun(tiles, targets, [tile], [], out var path, wallDistances: wallDistances))
            return;

        LayCable(grid, cableTiles, tile, cable);
        foreach (var step in path)
        {
            LayCable(grid, cableTiles, step, cable);
        }
    }

    /// <summary>
    ///     A door's run to the nearest cable of its own district, over the district's own tiles and none beside another
    ///         district's cable, so it never joins two networks; a door standing beside one cannot be cabled.
    /// </summary>
    private void LayDistrictDoorRun(
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> cableTiles,
        KsRaidPowerGridComponent gridComponent,
        Vector2i tile,
        EntProtoId cable,
        Dictionary<Vector2i, int> wallDistances)
    {
        var district = _powerGridSystem.GetLowVoltageDistrict(gridComponent, tile);
        bool Within(Vector2i other) => _powerGridSystem.GetLowVoltageDistrict(gridComponent, other) == district;
        if (HasForeignCableBeside(tile, cableTiles, Within))
        {
            Log.Info($"Raid power left the door at {tile} uncabled: it stands beside the cable of another district on {ToPrettyString(grid)}.");
            return;
        }

        var scope = GetUnneighbouredTiles(tiles.Where(pair => Within(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value), cableTiles, Within);
        LayDoorRun(grid, scope, cableTiles, [.. cableTiles.Where(Within)], tile, cable, wallDistances);
    }

    /// <summary>
    ///     Every anchored airlock on the grid that belongs to a zone, with its tile and its zone's door power.
    /// </summary>
    private List<(EntityUid Uid, Vector2i Tile, KsRaidDoorPower DoorPower)> GetDoorPowers(
        KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme)
    {
        var doors = new List<(EntityUid, Vector2i, KsRaidDoorPower)>();
        foreach (var airlock in _raidTileSystem.GetAirlocks(raidMapComponent, grid))
        {
            doors.Add((airlock.Uid, airlock.Tile, theme.Zones[airlock.Zone].DoorPower));
        }

        return doors;
    }
}
