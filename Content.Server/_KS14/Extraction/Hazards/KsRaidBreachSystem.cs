using System.Linq;
using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Signs;
using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC.Pathfinding;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Procedural;
using Content.Shared.EntityTable;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     Carves breached compartments out of a raid map's layout, before its tiles are locked. See
///         <see cref="KsRaidZone.Breaches"/>.
/// </summary>
/// <remarks>
///     A band of floor across a room, <see cref="KsRaidZoneBreaches.Width"/> rows of the room's floor (however
///         ragged: inner walls, pillars and steps in the outline are only floor that is not the room's), is taken out,
///         so raw bluespace shows through. The room's walls stay. A band that leaves every piece of the room with a
///         door is a <see cref="KsRaidBreachKind.Cut"/>: a shortcut, with the walk round still there. A band that
///         leaves a doorless pocket is an <see cref="KsRaidBreachKind.Island"/>: the way to the loot on it is across.
///         Every carve is checked by flood fill first and given up if it would cut anything off, so it may only shrink
///         the layout.
/// </remarks>
public sealed partial class KsRaidBreachSystem : EntitySystem
{
    [Dependency] private KsRaidHazardSystem _hazardSystem = default!;
    [Dependency] private KsRaidWallSignSystem _wallSignSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private EntityTableSystem _entityTableSystem = default!;
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;
    [Dependency] private EntityQuery<NpcTileDangerComponent> _tileDangerQuery = default!;

    /// <summary>
    ///     The least rows an island reaches back from the band, so it is a strip rather than a nook.
    /// </summary>
    private const int MinIslandRows = 2;

    /// <summary>
    ///     The most rows an island reaches back from the band.
    /// </summary>
    private const int MaxIslandRows = 6;

    /// <summary>
    ///     The least tiles of an island, so the loot has somewhere to lie.
    /// </summary>
    private const int MinIslandTiles = 6;

    /// <summary>
    ///     The least a band spans along its rows.
    /// </summary>
    private const int MinBandLength = 3;

    /// <summary>
    ///     A band across one room: some of the room's floor in <see cref="KsRaidZoneBreaches.Width"/> rows, and the
    ///         pocket that taking it out leaves with no door (none for a cut). A band "along x" is made of rows of
    ///         constant y.
    /// </summary>
    private sealed class BandCandidate
    {
        public bool RowsAlongX;
        public int Start;
        public KsRaidBreachKind Kind;
        public List<Vector2i> Band = new();
        public List<Vector2i> Island = new();
    }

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
            KsRaidRandom.Shuffle(roomIndices, random);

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
        var candidates = GetCandidates(room, doors, settings);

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

            if (!TryPlan(raidMap.Comp, settings, voidTiles, candidate, out var plan))
                continue;

            Apply(raidMap, grid, settings, hazardComponent, tiles, signed, voidTiles, roomIndex, doors, plan, random);
            return true;
        }

        return false;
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
    ///     Every band across the room that the theme's rules allow, judged on the room's own floor before the layout is
    ///         flood filled. For each axis and each run of <see cref="KsRaidZoneBreaches.Width"/> rows, the band is the
    ///         room's floor in those rows: all of it, and each connected piece of it when an inner wall or pillar parts
    ///         them. Rows need not be one run, nor the room a rectangle. The band keeps clear of every door, and taking
    ///         it out leaves either every piece of the room with a door (a cut, which splits the room or only holes it),
    ///         or one doorless pocket besides (an island, a strip of <see cref="MinIslandRows"/> to
    ///         <see cref="MaxIslandRows"/> rows and at most half the room).
    /// </summary>
    private static List<BandCandidate> GetCandidates(
        KsRaidRoom room,
        List<(Vector2i Door, Vector2i IntoRoom)> doors,
        KsRaidZoneBreaches settings)
    {
        var candidates = new List<BandCandidate>();
        if (room.Tiles.Count == 0 || doors.Count == 0)
            return candidates;

        var width = Math.Max(1, settings.Width);
        var roomTiles = new HashSet<Vector2i>(room.Tiles);
        var doorTiles = new List<Vector2i>();
        var entrances = new HashSet<Vector2i>();
        foreach (var (door, intoRoom) in doors)
        {
            doorTiles.Add(door);
            doorTiles.Add(door + intoRoom);
            entrances.Add(door + intoRoom);
        }

        foreach (var rowsAlongX in new[] { true, false })
        {
            var rowMin = room.Tiles.Min(tile => RowOf(rowsAlongX, tile));
            var rowMax = room.Tiles.Max(tile => RowOf(rowsAlongX, tile));

            for (var start = rowMin; start + width - 1 <= rowMax; start++)
            {
                var bandStart = start;
                var slice = room.Tiles.FindAll(tile => RowOf(rowsAlongX, tile) >= bandStart && RowOf(rowsAlongX, tile) < bandStart + width);
                if (slice.Count == 0)
                    continue;

                slice.Sort(KsTileOrder.Compare);
                var bands = new List<List<Vector2i>> { slice };
                var pieces = GetPieces(slice, new HashSet<Vector2i>(slice));
                if (pieces.Count > 1)
                    bands.AddRange(pieces);

                foreach (var band in bands)
                {
                    if (TryClassify(roomTiles, doorTiles, entrances, rowsAlongX, start, width, band) is { } candidate)
                        candidates.Add(candidate);
                }
            }
        }

        return candidates;
    }

    /// <summary>
    ///     What taking <paramref name="band"/> out of the room would make of it, judged on the room's own floor: a cut,
    ///         an island, or nothing allowed.
    /// </summary>
    private static BandCandidate? TryClassify(
        HashSet<Vector2i> roomTiles,
        List<Vector2i> doorTiles,
        HashSet<Vector2i> entrances,
        bool rowsAlongX,
        int start,
        int width,
        List<Vector2i> band)
    {
        var columnMin = band.Min(tile => ColumnOf(rowsAlongX, tile));
        var columnMax = band.Max(tile => ColumnOf(rowsAlongX, tile));
        if (columnMax - columnMin + 1 < MinBandLength)
            return null;

        // Nowhere near a door: neither the door nor the tile inside it touches the band, corners included.
        foreach (var doorTile in doorTiles)
        {
            foreach (var tile in band)
            {
                if (Math.Abs(tile.X - doorTile.X) <= 1 && Math.Abs(tile.Y - doorTile.Y) <= 1)
                    return null;
            }
        }

        var bandTiles = new HashSet<Vector2i>(band);
        var rest = new List<Vector2i>();
        foreach (var tile in roomTiles)
        {
            if (!bandTiles.Contains(tile))
                rest.Add(tile);
        }

        rest.Sort(KsTileOrder.Compare);
        List<Vector2i>? pocket = null;
        var withDoor = 0;
        foreach (var piece in GetPieces(rest, new HashSet<Vector2i>(rest)))
        {
            if (piece.Exists(entrances.Contains))
            {
                withDoor++;
                continue;
            }

            // Two pockets: one of them would be stranded with no loot and no way in.
            if (pocket != null)
                return null;

            pocket = piece;
        }

        if (withDoor == 0)
            return null;

        var candidate = new BandCandidate
        {
            RowsAlongX = rowsAlongX,
            Start = start,
            Kind = pocket == null ? KsRaidBreachKind.Cut : KsRaidBreachKind.Island,
            Band = band,
        };

        if (pocket == null)
            return candidate;

        // How far back from the band the pocket reaches, in rows.
        var depth = 0;
        foreach (var tile in pocket)
        {
            var row = RowOf(rowsAlongX, tile);
            depth = Math.Max(depth, row < start ? start - row : row - (start + width - 1));
        }

        if (depth < MinIslandRows || depth > MaxIslandRows || pocket.Count < MinIslandTiles || pocket.Count * 2 > roomTiles.Count)
            return null;

        candidate.Island = pocket;
        return candidate;
    }

    /// <summary>
    ///     The four-way connected pieces of <paramref name="tiles"/>, each in the order of <paramref name="ordered"/>,
    ///         which is the order they are found in.
    /// </summary>
    private static List<List<Vector2i>> GetPieces(List<Vector2i> ordered, HashSet<Vector2i> tiles)
    {
        var pieces = new List<List<Vector2i>>();
        var seen = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        foreach (var first in ordered)
        {
            if (!seen.Add(first))
                continue;

            var piece = new List<Vector2i>();
            queue.Enqueue(first);
            while (queue.TryDequeue(out var tile))
            {
                piece.Add(tile);
                foreach (var offset in KsRaidTileSystem.Neighbours)
                {
                    var next = tile + offset;
                    if (tiles.Contains(next) && seen.Add(next))
                        queue.Enqueue(next);
                }
            }

            piece.Sort(KsTileOrder.Compare);
            pieces.Add(piece);
        }

        return pieces;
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
    ///         must still be, from the first insertion, with the band's edge (and that of every breach before it) kept
    ///         off as the NPCs keep off them; an island must be cut off by the band alone, whatever the room's doors
    ///         said; and a cut must still be a detour of at least <see cref="KsRaidZoneBreaches.MinDetour"/> steps
    ///         between its sides.
    /// </summary>
    private static bool TryPlan(
        KsRaidMapComponent raidMap,
        KsRaidZoneBreaches settings,
        HashSet<Vector2i> voidTiles,
        BandCandidate candidate,
        out BreachPlan plan)
    {
        plan = new BreachPlan
        {
            Kind = candidate.Kind,
            Band = new List<Vector2i>(candidate.Band),
            Island = new List<Vector2i>(candidate.Island),
        };

        // The edge: every tile of the layout against the band, the island's included.
        var bandTiles = new HashSet<Vector2i>(plan.Band);
        var edge = new HashSet<Vector2i>();
        foreach (var tile in plan.Band)
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (!bandTiles.Contains(next) && raidMap.Distance.ContainsKey(next))
                    edge.Add(next);
            }
        }

        plan.Edge = edge.ToList();
        if (plan.Edge.Count == 0)
            return false;

        var removed = new HashSet<Vector2i>(plan.Band);
        removed.UnionWith(plan.Island);

        // The layout as a whole: nothing that was walkable is cut off, nobody's way to anywhere is lost.
        var first = raidMap.InsertionTiles.Count > 0 ? raidMap.InsertionTiles[0] : default;
        if (raidMap.InsertionTiles.Count == 0 || removed.Contains(first))
            return false;

        var reach = Walk(raidMap, new[] { first }, removed);
        if (!ReachesEverything(raidMap, reach, removed) || !ReachesAll(reach, raidMap.InsertionTiles) || !ReachesAll(reach, raidMap.ExtractionTiles))
            return false;

        // An island is one only if the band alone cuts it off: a band across part of a room can leave its side joined to
        // the rest round the end of an inner wall.
        if (candidate.Kind == KsRaidBreachKind.Island)
        {
            var reachPastBand = Walk(raidMap, new[] { first }, new HashSet<Vector2i>(plan.Band));
            if (plan.Island.Exists(reachPastBand.ContainsKey))
                return false;
        }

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
            var width = Math.Max(1, settings.Width);
            var lowEdge = plan.Edge.FindAll(tile => RowOf(candidate.RowsAlongX, tile) < candidate.Start);
            var highEdge = plan.Edge.FindAll(tile => RowOf(candidate.RowsAlongX, tile) >= candidate.Start + width);
            if (lowEdge.Count == 0 || highEdge.Count == 0)
                return false;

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
        plan.Band.Sort(KsTileOrder.Compare);
        plan.Island.Sort(KsTileOrder.Compare);
        plan.Edge.Sort(KsTileOrder.Compare);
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
        // Nothing stays over a hole: not what is anchored, not what lies there. Only what stands on the band, by the
        // tile its position is on: a wide thing that merely reaches over it from beside stays.
        var band = new HashSet<Vector2i>(plan.Band);
        var onBand = new HashSet<EntityUid>();
        foreach (var uid in _lookupSystem.GetLocalEntitiesIntersecting(grid.Owner, plan.Band))
        {
            var transformComponent = Transform(uid);
            if (transformComponent.ParentUid == grid.Owner
                && band.Contains(_mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates)))
            {
                onBand.Add(uid);
            }
        }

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
                _wallSignSystem.PlaceSign(grid, tiles, signed, doorSign, door, outward, arrowRotation: null);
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
        KsRaidRandom.Shuffle(lootTiles, random);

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
