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
using Content.Shared.Doors.Components;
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
    [Dependency] private EntityQuery<AirlockComponent> _airlockQuery = default!;
    [Dependency] private EntityQuery<ExtensionCableReceiverComponent> _extensionReceiverQuery = default!;
    [Dependency] private EntityQuery<NodeContainerComponent> _nodeContainerQuery = default!;
    [Dependency] private NodeGroupSystem _nodeGroupSystem = default!;

    /// <summary>
    ///     What a step of new cable costs onto a tile holding something that stops a mob (a wall, a machine), against 1
    ///         onto open floor or a door, as AutoCabling weighs it.
    /// </summary>
    private const int BlockedCableCost = 20;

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
    ///     Joins every low-voltage cable on the grid to the plant's network, one network at a time, nearest first:
    ///         AutoCabling joins the atlas into one network, but later stages (breaches) can cut it into several, and a
    ///         cable terminal keeps two touching cables apart. What is joined is the engine's own answer: the node groups
    ///         after an update, not a model of them. Each join is the cheapest run of new cable
    ///         (<see cref="TryFindCableRun"/>) from the plant's network to a cable outside it.
    /// </summary>
    private void ConnectPlant(
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> cableTiles,
        Vector2i generatorTile,
        EntProtoId cable)
    {
        var cutEdges = GetTerminalCutEdges(grid);

        // Every pass lays cable on at least one tile without any, so this ends.
        while (true)
        {
            _nodeGroupSystem.ForceUpdate();
            var (joined, apart) = GetLowVoltageNetworkSplit(grid, generatorTile);
            if (apart.Count == 0)
                return;

            var laid = 0;
            if (TryFindCableRun(tiles, apart, joined, cutEdges, out var path))
            {
                foreach (var tile in path)
                {
                    laid += LayCable(grid, cableTiles, tile, cable) ? 1 : 0;
                }
            }

            if (laid == 0)
            {
                Log.Error($"Raid power could not join {apart.Count} low-voltage cable tiles to the plant's network on {ToPrettyString(grid)}.");
                return;
            }
        }
    }

    /// <summary>
    ///     The tiles of the grid's low-voltage cables on the same node group as the one on
    ///         <paramref name="generatorTile"/>, and the tiles of those on any other. Node groups are read as they
    ///         stand, so update them first.
    /// </summary>
    private (HashSet<Vector2i> Joined, HashSet<Vector2i> Apart) GetLowVoltageNetworkSplit(Entity<MapGridComponent> grid, Vector2i generatorTile)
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
                var node = nodeContainerComponent.Nodes.Values.FirstOrDefault(node => node is CableNode);
                groupOfTile[_mapSystem.TileIndicesFor(grid, transformComponent.Coordinates)] = node?.NodeGroup;
            }
        }

        var plantGroup = groupOfTile.GetValueOrDefault(generatorTile);
        var joined = new HashSet<Vector2i>();
        var apart = new HashSet<Vector2i>();
        foreach (var (tile, group) in groupOfTile)
        {
            (group != null && group == plantGroup ? joined : apart).Add(tile);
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
    ///     The cheapest run of tiles over the grid (<see cref="BlockedCableCost"/>) from any of
    ///         <paramref name="sources"/> to the nearest of <paramref name="targets"/> that is not one of them, never
    ///         stepping across one of <paramref name="cutEdges"/>; ties go by <see cref="KsTileOrder"/>.
    ///         <paramref name="path"/> holds the tiles between the two, none of which holds cable yet if every cable
    ///         tile is a source or a target. False if no target is left to reach.
    /// </summary>
    private static bool TryFindCableRun(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> targets,
        HashSet<Vector2i> sources,
        HashSet<(Vector2i, Vector2i)> cutEdges,
        out List<Vector2i> path)
    {
        path = new List<Vector2i>();
        var costs = new Dictionary<Vector2i, int>();
        var previous = new Dictionary<Vector2i, Vector2i>();
        var frontier = new PriorityQueue<Vector2i, (int Cost, Vector2i Tile)>(Comparer<(int Cost, Vector2i Tile)>.Create(
            (first, second) => first.Cost != second.Cost
                ? first.Cost.CompareTo(second.Cost)
                : KsTileOrder.Compare(first.Tile, second.Tile)));

        foreach (var tile in sources)
        {
            costs[tile] = 0;
            frontier.Enqueue(tile, (0, tile));
        }

        while (frontier.TryDequeue(out var tile, out var priority))
        {
            if (priority.Cost > costs[tile])
                continue;

            if (!sources.Contains(tile) && targets.Contains(tile))
            {
                for (var step = previous[tile]; !sources.Contains(step); step = previous[step])
                {
                    path.Add(step);
                }

                return true;
            }

            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (!tiles.TryGetValue(next, out var flags) || cutEdges.Contains((tile, next)))
                    continue;

                var cost = priority.Cost + ((flags & KsRaidTileFlags.Blocked) != 0 ? BlockedCableCost : 1);
                if (costs.TryGetValue(next, out var known) && known <= cost)
                    continue;

                costs[next] = cost;
                previous[next] = tile;
                frontier.Enqueue(next, (cost, next));
            }
        }

        return false;
    }

    /// <summary>
    ///     Powers each airlock as its zone's <see cref="KsRaidZone.DoorPower"/> says. A door belongs to the zone of a
    ///         room it opens into, or, opening into none, to the zone of its tile. With the plant on the network, a
    ///         <see cref="KsRaidDoorPower.Plant"/> door that no cable reaches is cabled to the nearest cable, in
    ///         <see cref="KsTileOrder"/>, so each run can end on the one before; <see cref="ConnectPlant"/>, run after,
    ///         joins whatever these runs end on to the plant's network, so they need not know what is joined.
    /// </summary>
    private void ApplyDoorPower(
        KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> cableTiles,
        KsRaidThemePrototype theme,
        KsRaidPowerSettings power)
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
        foreach (var (doorUid, tile) in plantDoors)
        {
            if (_extensionReceiverQuery.TryComp(doorUid, out var receiverComponent)
                && receiverComponent.Provider == null
                && TryFindCableRun(tiles, cableTiles, [tile], [], out var path))
            {
                LayCable(grid, cableTiles, tile, power.Cable);
                foreach (var step in path)
                {
                    LayCable(grid, cableTiles, step, power.Cable);
                }
            }
        }
    }

    /// <summary>
    ///     Every anchored airlock on the grid that belongs to a zone, with its tile and its zone's door power.
    /// </summary>
    private List<(EntityUid Uid, Vector2i Tile, KsRaidDoorPower DoorPower)> GetDoorPowers(
        KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme)
    {
        var zoneOfRoomTile = new Dictionary<Vector2i, int>();
        foreach (var room in raidMapComponent.Rooms)
        {
            foreach (var tile in room.Tiles)
            {
                zoneOfRoomTile[tile] = room.Zone;
            }
        }

        var zoneOfTile = _raidTileSystem.GetZoneOfTiles(raidMapComponent, grid);
        var doors = new List<(EntityUid, Vector2i, KsRaidDoorPower)>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            if (!_airlockQuery.HasComp(childUid))
                continue;

            var transformComponent = Transform(childUid);
            if (!transformComponent.Anchored)
                continue;

            var tile = _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates);
            if (GetDoorZone(tile, zoneOfRoomTile, zoneOfTile) is { } zone)
                doors.Add((childUid, tile, theme.Zones[zone].DoorPower));
        }

        return doors;
    }

    private static int? GetDoorZone(Vector2i tile, Dictionary<Vector2i, int> zoneOfRoomTile, Dictionary<Vector2i, int> zoneOfTile)
    {
        foreach (var offset in Neighbours)
        {
            if (zoneOfRoomTile.TryGetValue(tile + offset, out var roomZone))
                return roomZone;
        }

        return zoneOfTile.TryGetValue(tile, out var zone) ? zone : null;
    }
}
