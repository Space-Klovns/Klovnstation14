using System.Linq;
using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC.Pathfinding;
using Content.Shared._KS14.Extraction;
using Content.Shared.EntityTable;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     Carves breached compartments out of a raid map's layout, before its tiles are locked. See
///         <see cref="KsRaidZone.Breaches"/>.
/// </summary>
/// <remarks>
///     A band of floor across a room, <see cref="KsRaidZoneBreaches.Width"/> tiles wide and from wall to wall, is
///         taken out, so raw bluespace shows through. The room's walls stay. A band across a room with a door on each
///         side is a <see cref="KsRaidBreachKind.Cut"/>: a shortcut, with the walk round still there. A band that
///         leaves two or three rows at a doorless end is an <see cref="KsRaidBreachKind.Island"/>: the way to the
///         loot on it is across. Every carve is checked by flood fill first and given up if it would cut anything
///         off, so it may only shrink the layout.
/// </remarks>
public sealed partial class KsRaidBreachSystem : EntitySystem
{
    [Dependency] private KsRaidHazardSystem _hazardSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private EntityTableSystem _entityTableSystem = default!;
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;
    [Dependency] private EntityQuery<NpcTileDangerComponent> _tileDangerQuery = default!;

    /// <summary>
    ///     The least rows a side of a cut keeps: its edge row against the void and two more.
    /// </summary>
    private const int MinCutSideRows = 3;

    private const int MinIslandRows = 2;

    private const int MaxIslandRows = 3;

    private const int MinBandLength = 3;

    /// <summary>
    ///     A band across one room, as its rows. A band "along x" is made of rows of constant y.
    /// </summary>
    /// <param name="Start">The first row of the band; the rows either side of it are the edge rows.</param>
    /// <param name="IslandOnLowSide">For an island: whether it is the side of the lower rows.</param>
    private readonly record struct BandCandidate(
        bool RowsAlongX,
        int Start,
        KsRaidBreachKind Kind,
        bool IslandOnLowSide,
        int ColumnMin,
        int ColumnMax,
        int RowMin,
        int RowMax);

    /// <summary>
    ///     Cuts the breaches the theme asks for out of the layout. It may only shrink the layout, never split it.
    /// </summary>
    public void Carve(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random)
    {
        if (!theme.Zones.Exists(zone => zone.Breaches != null))
            return;

        var hazardComponent = EnsureComp<KsRaidHazardComponent>(raidMap.Owner);
        var tiles = _raidTileSystem.ClassifyTiles(grid);
        var groups = _hazardSystem.GetGroups(raidMap.Comp);

        var signed = new HashSet<Vector2i>();
        var voidTiles = new HashSet<Vector2i>();
        var perZone = new Dictionary<int, int>();
        foreach (var (zone, groupRooms) in groups)
        {
            if (theme.Zones[zone].Breaches is not { } settings)
                continue;

            // Drawn for every group, so the stream does not depend on what the others came to.
            var countRoll = random.Next(settings.MinPerGroup, Math.Max(settings.MinPerGroup, settings.MaxPerGroup) + 1);
            var roomIndices = groupRooms.FindAll(roomIndex => IsBreachableRoom(raidMap.Comp, raidMap.Comp.Rooms[roomIndex]));
            KsRaidHazardSystem.Shuffle(roomIndices, random);

            var placed = 0;
            foreach (var roomIndex in roomIndices)
            {
                if (placed >= countRoll)
                    break;

                if (!TryBreachRoom(raidMap, grid, settings, hazardComponent, tiles, signed, voidTiles, roomIndex, random))
                    continue;

                perZone[zone] = perZone.GetValueOrDefault(zone) + 1;
                placed++;
            }
        }

        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {hazardComponent.Breaches.Count} breaches ({string.Join(", ", perZone.OrderBy(pair => pair.Key).Select(pair => $"zone {pair.Key}: {pair.Value}"))})");
    }

    /// <summary>
    ///     A room of a sector (or of a map without sectors) that nothing else has claimed, with no insertion and no
    ///         extraction point in it.
    /// </summary>
    private static bool IsBreachableRoom(KsRaidMapComponent raidMap, KsRaidRoom room)
    {
        if (room.Role != KsRaidRoomRole.Outer || room.Ring != KsRaidRing.Outer || room.Hazard != KsRaidRoomHazard.None)
            return false;

        foreach (var tile in room.Tiles)
        {
            if (raidMap.InsertionTiles.Contains(tile) || raidMap.ExtractionTiles.Contains(tile))
                return false;
        }

        return true;
    }

    private bool TryBreachRoom(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidZoneBreaches settings,
        KsRaidHazardComponent hazardComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed,
        HashSet<Vector2i> voidTiles,
        int roomIndex,
        System.Random random)
    {
        var room = raidMap.Comp.Rooms[roomIndex];
        var doors = KsRaidHazardSystem.GetRoomDoors(raidMap.Comp, room, tiles);
        var candidates = GetCandidates(raidMap.Comp, room, doors, settings);

        while (candidates.Count > 0)
        {
            // The kind is drawn by weight among what is left; a kind with no weight is never drawn.
            var cutWeight = candidates.Exists(candidate => candidate.Kind == KsRaidBreachKind.Cut) ? Math.Max(settings.CutWeight, 0f) : 0f;
            var islandWeight = candidates.Exists(candidate => candidate.Kind == KsRaidBreachKind.Island) ? Math.Max(settings.IslandWeight, 0f) : 0f;
            if (cutWeight + islandWeight <= 0f)
                return false;

            var kind = random.NextDouble() * (cutWeight + islandWeight) < cutWeight ? KsRaidBreachKind.Cut : KsRaidBreachKind.Island;
            var ofKind = candidates.FindAll(candidate => candidate.Kind == kind);
            var candidate = ofKind[random.Next(ofKind.Count)];
            candidates.Remove(candidate);

            if (!TryPlan(raidMap.Comp, room, settings, voidTiles, candidate, out var plan))
                continue;

            Apply(raidMap, grid, settings, hazardComponent, tiles, signed, voidTiles, roomIndex, doors, plan, random);
            return true;
        }

        return false;
    }

    private static Vector2i At(bool rowsAlongX, int row, int column)
    {
        return rowsAlongX ? new Vector2i(column, row) : new Vector2i(row, column);
    }

    private static int RowOf(bool rowsAlongX, Vector2i tile)
    {
        return rowsAlongX ? tile.Y : tile.X;
    }

    private static int ColumnOf(bool rowsAlongX, Vector2i tile)
    {
        return rowsAlongX ? tile.X : tile.Y;
    }

    /// <summary>
    ///     Every band across the room that the theme's rules allow, before anything is checked by flood fill: wall to
    ///         wall over full rows, nowhere near a door, and leaving each side either a cut's worth of rows with a door
    ///         in it, or (for an island) two or three rows with no door and a side with a door to cross from.
    /// </summary>
    private static List<BandCandidate> GetCandidates(
        KsRaidMapComponent raidMap,
        KsRaidRoom room,
        List<(Vector2i Door, Vector2i IntoRoom)> doors,
        KsRaidZoneBreaches settings)
    {
        var candidates = new List<BandCandidate>();
        var width = Math.Max(1, settings.Width);

        foreach (var rowsAlongX in new[] { true, false })
        {
            var rows = new Dictionary<int, (int Min, int Max, int Count)>();
            foreach (var tile in room.Tiles)
            {
                var row = RowOf(rowsAlongX, tile);
                var column = ColumnOf(rowsAlongX, tile);
                rows[row] = rows.TryGetValue(row, out var extent)
                    ? (Math.Min(extent.Min, column), Math.Max(extent.Max, column), extent.Count + 1)
                    : (column, column, 1);
            }

            if (rows.Count == 0)
                continue;

            var rowMin = rows.Keys.Min();
            var rowMax = rows.Keys.Max();
            var doorRows = doors.ConvertAll(door => RowOf(rowsAlongX, door.Door + door.IntoRoom));

            for (var start = rowMin + MinIslandRows; start + width - 1 <= rowMax - MinIslandRows; start++)
            {
                var edgeLow = start - 1;
                var edgeHigh = start + width;
                if (!TryGetBandColumns(raidMap, rows, rowsAlongX, edgeLow, edgeHigh, out var columnMin, out var columnMax))
                    continue;

                // Rows of the room below the low edge row and above the high one, the edge rows included.
                var depthLow = start - rowMin;
                var depthHigh = rowMax - edgeHigh + 1;

                var doorLow = false;
                var doorHigh = false;
                var nearDoor = false;
                foreach (var doorRow in doorRows)
                {
                    if (doorRow >= edgeLow && doorRow <= edgeHigh)
                        nearDoor = true;
                    else if (doorRow < edgeLow)
                        doorLow = true;
                    else
                        doorHigh = true;
                }

                if (nearDoor)
                    continue;

                if (doorLow && doorHigh && depthLow >= MinCutSideRows && depthHigh >= MinCutSideRows)
                {
                    candidates.Add(new BandCandidate(rowsAlongX, start, KsRaidBreachKind.Cut, false, columnMin, columnMax, rowMin, rowMax));
                }
                else if (!doorLow && doorHigh && depthLow is >= MinIslandRows and <= MaxIslandRows && depthHigh >= MinCutSideRows)
                {
                    candidates.Add(new BandCandidate(rowsAlongX, start, KsRaidBreachKind.Island, true, columnMin, columnMax, rowMin, rowMax));
                }
                else if (!doorHigh && doorLow && depthHigh is >= MinIslandRows and <= MaxIslandRows && depthLow >= MinCutSideRows)
                {
                    candidates.Add(new BandCandidate(rowsAlongX, start, KsRaidBreachKind.Island, false, columnMin, columnMax, rowMin, rowMax));
                }
            }
        }

        return candidates;
    }

    /// <summary>
    ///     Whether the rows from <paramref name="edgeLow"/> to <paramref name="edgeHigh"/> are all there, run over the
    ///         same full stretch of columns of at least <see cref="MinBandLength"/>, with a wall (nothing that can be
    ///         walked on) past both ends of every one of them.
    /// </summary>
    private static bool TryGetBandColumns(
        KsRaidMapComponent raidMap,
        Dictionary<int, (int Min, int Max, int Count)> rows,
        bool rowsAlongX,
        int edgeLow,
        int edgeHigh,
        out int columnMin,
        out int columnMax)
    {
        columnMin = 0;
        columnMax = 0;
        for (var row = edgeLow; row <= edgeHigh; row++)
        {
            if (!rows.TryGetValue(row, out var extent) || extent.Count != extent.Max - extent.Min + 1)
                return false;

            if (row == edgeLow)
            {
                columnMin = extent.Min;
                columnMax = extent.Max;
            }
            else if (extent.Min != columnMin || extent.Max != columnMax)
            {
                return false;
            }

            if (raidMap.Distance.ContainsKey(At(rowsAlongX, row, columnMin - 1))
                || raidMap.Distance.ContainsKey(At(rowsAlongX, row, columnMax + 1)))
            {
                return false;
            }
        }

        return columnMax - columnMin + 1 >= MinBandLength;
    }

    private sealed class BreachPlan
    {
        public KsRaidBreachKind Kind;
        public List<Vector2i> Band = new();
        public List<Vector2i> Island = new();
        public List<Vector2i> Edge = new();
        public Dictionary<Vector2i, int> NewDistance = new();
    }

    /// <summary>
    ///     Flood fills the layout without the tiles the candidate would take: every tile of it that could be walked to
    ///         must still be, from the first insertion, with the band's edge rows (and those of every breach before it)
    ///         kept off as the NPCs keep off them; and a cut must still be a detour of at least
    ///         <see cref="KsRaidZoneBreaches.MinDetour"/> steps between its halves.
    /// </summary>
    private static bool TryPlan(
        KsRaidMapComponent raidMap,
        KsRaidRoom room,
        KsRaidZoneBreaches settings,
        HashSet<Vector2i> voidTiles,
        BandCandidate candidate,
        out BreachPlan plan)
    {
        plan = new BreachPlan { Kind = candidate.Kind };
        var width = Math.Max(1, settings.Width);
        var edgeLow = candidate.Start - 1;
        var edgeHigh = candidate.Start + width;

        for (var row = candidate.Start; row < edgeHigh; row++)
        {
            for (var column = candidate.ColumnMin; column <= candidate.ColumnMax; column++)
            {
                plan.Band.Add(At(candidate.RowsAlongX, row, column));
            }
        }

        for (var column = candidate.ColumnMin; column <= candidate.ColumnMax; column++)
        {
            plan.Edge.Add(At(candidate.RowsAlongX, edgeLow, column));
            plan.Edge.Add(At(candidate.RowsAlongX, edgeHigh, column));
        }

        if (candidate.Kind == KsRaidBreachKind.Island)
        {
            foreach (var tile in room.Tiles)
            {
                var row = RowOf(candidate.RowsAlongX, tile);
                if (candidate.IslandOnLowSide ? row <= edgeLow : row >= edgeHigh)
                    plan.Island.Add(tile);
            }
        }

        var removed = new HashSet<Vector2i>(plan.Band);
        removed.UnionWith(plan.Island);

        // The layout as a whole: nothing that was walkable is cut off, nobody's way to anywhere is lost.
        var first = raidMap.InsertionTiles.Count > 0 ? raidMap.InsertionTiles[0] : default;
        if (raidMap.InsertionTiles.Count == 0 || removed.Contains(first))
            return false;

        var reach = Walk(raidMap, new[] { first }, removed);
        if (!ReachesEverything(raidMap, reach, removed) || !ReachesAll(reach, raidMap.InsertionTiles) || !ReachesAll(reach, raidMap.ExtractionTiles))
            return false;

        // As the NPCs see it: the edge rows are not for walking on either.
        var keepOff = new HashSet<Vector2i>(removed);
        keepOff.UnionWith(plan.Edge);
        keepOff.UnionWith(voidTiles);
        if (keepOff.Contains(first))
            return false;

        var npcReach = Walk(raidMap, new[] { first }, keepOff);
        if (!ReachesEverything(raidMap, npcReach, keepOff))
            return false;

        if (candidate.Kind == KsRaidBreachKind.Cut)
        {
            var lowEdge = new List<Vector2i>();
            var highEdge = new List<Vector2i>();
            for (var column = candidate.ColumnMin; column <= candidate.ColumnMax; column++)
            {
                lowEdge.Add(At(candidate.RowsAlongX, edgeLow, column));
                highEdge.Add(At(candidate.RowsAlongX, edgeHigh, column));
            }

            // Walking round from one half to the other is a trip, or the shortcut is no shortcut.
            var round = Walk(raidMap, lowEdge, removed);
            var shortest = int.MaxValue;
            foreach (var tile in highEdge)
            {
                if (round.TryGetValue(tile, out var steps))
                    shortest = Math.Min(shortest, steps);
            }

            if (shortest < settings.MinDetour)
                return false;
        }

        plan.NewDistance = Walk(raidMap, raidMap.InsertionTiles, removed);
        plan.Band.Sort(KsRaidHazardSystem.CompareTiles);
        plan.Island.Sort(KsRaidHazardSystem.CompareTiles);
        plan.Edge.Sort(KsRaidHazardSystem.CompareTiles);
        return true;
    }

    /// <summary>
    ///     Steps by foot from the nearest of <paramref name="sources"/> over the tiles of the layout, four ways, never
    ///         onto <paramref name="removed"/>.
    /// </summary>
    private static Dictionary<Vector2i, int> Walk(
        KsRaidMapComponent raidMap,
        IEnumerable<Vector2i> sources,
        HashSet<Vector2i> removed)
    {
        var walk = new Dictionary<Vector2i, int>();
        var queue = new Queue<Vector2i>();
        foreach (var source in sources)
        {
            if (!removed.Contains(source) && walk.TryAdd(source, 0))
                queue.Enqueue(source);
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (raidMap.Distance.ContainsKey(next) && !removed.Contains(next) && walk.TryAdd(next, walk[tile] + 1))
                    queue.Enqueue(next);
            }
        }

        return walk;
    }

    private static bool ReachesEverything(KsRaidMapComponent raidMap, Dictionary<Vector2i, int> reach, HashSet<Vector2i> removed)
    {
        foreach (var tile in raidMap.Distance.Keys)
        {
            if (!removed.Contains(tile) && !reach.ContainsKey(tile))
                return false;
        }

        return true;
    }

    private static bool ReachesAll(Dictionary<Vector2i, int> reach, List<Vector2i> tiles)
    {
        return tiles.TrueForAll(reach.ContainsKey);
    }

    /// <summary>
    ///     Does what <see cref="TryPlan"/> checked: clears the band of everything on it, takes the floor out, stocks
    ///         the island, hands the edge to the NPCs as void, hangs the signs, and brings the layout in line.
    /// </summary>
    private void Apply(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidZoneBreaches settings,
        KsRaidHazardComponent hazardComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed,
        HashSet<Vector2i> voidTiles,
        int roomIndex,
        List<(Vector2i Door, Vector2i IntoRoom)> doors,
        BreachPlan plan,
        System.Random random)
    {
        // Nothing stays over a hole: not what is anchored, not what lies there.
        var onBand = _lookupSystem.GetLocalEntitiesIntersecting(grid.Owner, plan.Band);
        foreach (var tile in plan.Band)
        {
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                onBand.Add(anchoredUid.Value);
            }
        }

        foreach (var uid in onBand)
        {
            if (uid != grid.Owner && uid != raidMap.Owner && !TerminatingOrDeleted(uid))
                Del(uid);
        }

        var changes = new List<(Vector2i GridIndices, Tile Tile)>();
        foreach (var tile in plan.Band)
        {
            changes.Add((tile, Tile.Empty));
            tiles.Remove(tile);
        }

        _mapSystem.SetTiles(grid, changes);

        var room = raidMap.Comp.Rooms[roomIndex];
        var removed = new HashSet<Vector2i>(plan.Band);
        removed.UnionWith(plan.Island);

        if (plan.Kind == KsRaidBreachKind.Island)
            StockIsland(grid, settings, tiles, plan.Island, random);

        PlaceEdgeMarker(grid, settings, plan.Edge);

        if (settings.DoorSign is { } doorSign)
        {
            foreach (var (door, intoRoom) in doors)
            {
                var outward = -intoRoom;
                _hazardSystem.PlaceSign(grid, tiles, signed, doorSign, door, outward, new Vector2(outward.X, outward.Y).ToAngle() + KsRaidHazardSystem.WorldVecOffset);
            }
        }

        // The layout, to match the map: the room is smaller, every walk can only have got longer.
        room.Tiles.RemoveAll(removed.Contains);
        raidMap.Comp.Distance = plan.NewDistance;
        foreach (var other in raidMap.Comp.Rooms)
        {
            var nearest = int.MaxValue;
            foreach (var tile in other.Tiles)
            {
                nearest = Math.Min(nearest, raidMap.Comp.Distance[tile]);
            }

            other.Distance = nearest;
        }

        room.Hazard |= KsRaidRoomHazard.Breached;
        hazardComponent.Breaches.Add(new KsRaidBreach(roomIndex, plan.Kind, plan.Band, plan.Island));
        hazardComponent.ReservedTiles.UnionWith(plan.Island);
        hazardComponent.ReservedTiles.UnionWith(plan.Edge);
        voidTiles.UnionWith(plan.Edge);
    }

    /// <summary>
    ///     The loot of the island table lies on the island's free floor, one to a tile, drawn with the carve's stream.
    /// </summary>
    private void StockIsland(
        Entity<MapGridComponent> grid,
        KsRaidZoneBreaches settings,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        List<Vector2i> island,
        System.Random random)
    {
        if (settings.IslandLoot is not { } lootTable)
            return;

        var lootTiles = island.FindAll(tile => (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) != 0);
        KsRaidHazardSystem.Shuffle(lootTiles, random);

        var next = 0;
        for (var roll = 0; roll < settings.IslandLootRolls; roll++)
        {
            foreach (var prototype in _entityTableSystem.GetSpawns(ProtoMan.Index(lootTable), random))
            {
                if (next >= lootTiles.Count)
                    return;

                SpawnAtPosition(prototype, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, lootTiles[next++]));
            }
        }
    }

    /// <summary>
    ///     An anchored marker on the first edge tile, posing the void danger on every edge tile of the breach.
    /// </summary>
    private void PlaceEdgeMarker(Entity<MapGridComponent> grid, KsRaidZoneBreaches settings, List<Vector2i> edge)
    {
        if (settings.EdgeMarker is not { } marker)
        {
            Log.Error("A breach theme has no edge marker: NPCs will walk into the void");
            return;
        }

        var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, edge[0]);
        var markerUid = SpawnAttachedTo(marker, coordinates);

        var transformComponent = Transform(markerUid);
        if (!transformComponent.Anchored)
            _transformSystem.AnchorEntity((markerUid, transformComponent));

        if (_tileDangerQuery.TryComp(markerUid, out var dangerComponent))
            _pathfindingSystem.SetTileDangerArea((markerUid, dangerComponent), edge);
        else
            Log.Error($"The breach edge marker {marker} has no {nameof(NpcTileDangerComponent)}: NPCs will walk into the void");
    }
}
