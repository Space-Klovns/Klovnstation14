// KS14: added in this fork
using System.Numerics;
using System.Runtime.InteropServices;
using Content.Server._KS14.NPC.Dangers;
using Content.Server._KS14.NPC.Pathfinding;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.NPC.Pathfinding;

/// <summary>
///     Tiles that are dangerous to walk onto, for NPCs that avoid that sort of danger. See
///         <see cref="NpcAvoidsTileDangerComponent"/>. Fires start and go out all the time, and the navmesh is shared and dear
///         to rebuild, so dangers are kept beside it, and only raise what a poly costs a request that avoids them.
///         Raising a cost also leaves the coarse maps' estimates good: they never come out above the true cost. Tiles touching
///         a danger cost a little more too, so that a path gives it room rather than turning hard beside it at a run.
/// </summary>
/// <remarks>
///     Fires, blasts and flashes are swept for on demand, at most every <see cref="TileDangerRefreshInterval"/>, when an
///         NPC that avoids one of them asks what it avoids, so with no such NPC about this costs nothing, and otherwise what
///         is burning rather than the size of the map. Impassable dangers, which every NPC avoids, are kept apart and
///         rebuilt only when a source of one changes (<see cref="SetTileDangers"/>), so that the many NPCs that avoid
///         nothing else never pay for the sweep. Read on the search threads, written here: steering, which asks for this,
///         never runs alongside a search.
///
///     Kept per grid as well as per tile, so that what an NPC avoids is only what there is on its own grid: a fire on
///         another map leaves it walking straight at its target. Some dangers are walls rather than costs
///         (<see cref="ImpassableDangers"/>), and every NPC avoids those (<see cref="AlwaysAvoidedDangers"/>), bar the factions
///         their sources exempt (<see cref="NpcTileDangerComponent.ExemptFactions"/>).
/// </remarks>
public sealed partial class PathfindingSystem
{
    private static readonly TimeSpan TileDangerRefreshInterval = TimeSpan.FromSeconds(0.5);

    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;

    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;

    [Dependency] private EntityQuery<NpcAvoidsTileDangerComponent> _avoidsTileDangerQuery = default!;
    [Dependency] private EntityQuery<NpcFactionMemberComponent> _factionMemberQuery = default!;
    [Dependency] private EntityQuery<NpcTileDangerComponent> _tileDangerQuery = default!;

    /// <summary>
    ///     Dangers that are a wall to a path that avoids them, not a cost: no NPC means to cross one, even with no other way.
    ///         It gets no path instead, and its HTN plans something else.
    /// </summary>
    public const NpcTileDangerKind ImpassableDangers = NpcTileDangerKind.Shock | NpcTileDangerKind.Radiation | NpcTileDangerKind.Void;

    /// <summary>
    ///     Dangers every NPC avoids, whether it has <see cref="NpcAvoidsTileDangerComponent"/> or not: walking into one is
    ///         never what any NPC means to do.
    /// </summary>
    public const NpcTileDangerKind AlwaysAvoidedDangers = NpcTileDangerKind.Shock | NpcTileDangerKind.Radiation | NpcTileDangerKind.Void;

    /// <summary>
    ///     How far apart the points looked at along a straight walk are, in tiles, for <see cref="CrossesAvoidedDanger"/>.
    /// </summary>
    private const float CrossingSampleSpacing = 0.25f;

    /// <summary>
    ///     The longest straight walk <see cref="CrossesAvoidedDanger"/> looks along, in tiles; anything longer counts as
    ///         crossing, so takes a path. Steering walks straight at nothing further than 30 tiles anyway.
    /// </summary>
    private const float CrossingMaxLength = 64f;

    /// <summary>
    ///     What a tile poses, and what it and the tiles touching it pose between them.
    /// </summary>
    private struct TileDanger
    {
        public NpcTileDangerKind Posed;
        public NpcTileDangerKind Near;
    }

    /// <summary>
    ///     The sorts of danger on a grid: every one there is, and those with a source that exempts nobody.
    /// </summary>
    private struct GridDangers
    {
        public NpcTileDangerKind Present;
        public NpcTileDangerKind Unexempt;
    }

    /// <summary>
    ///     Dangers by tile and by grid, from one sort of source. There are two: <see cref="_impassableDangers"/> and
    ///         <see cref="_sweptDangers"/>, which never hold the same sort of danger, so that what one holds of a sort is
    ///         all there is of it.
    /// </summary>
    private sealed class TileDangerLayer
    {
        /// <summary>
        ///     Each tile of a chunk, by <see cref="PathPoly.TileIndex"/>. Only chunks with a danger in or next to them.
        ///         Tiles near one are worked out here rather than looked up on the way, as a search reads this far more often.
        /// </summary>
        public readonly Dictionary<PathChunkKey, TileDanger[]> Tiles = new();

        /// <summary>
        ///     Cleared arrays from <see cref="Tiles"/>, so that a fire burning on does not allocate.
        /// </summary>
        public readonly Stack<TileDanger[]> SpareTiles = new();

        /// <summary>
        ///     Each grid with a danger on it.
        /// </summary>
        public readonly Dictionary<EntityUid, GridDangers> Grids = new();

        /// <summary>
        ///     For a sort of danger on a grid whose every source there exempts some factions, the factions they all exempt.
        /// </summary>
        public readonly Dictionary<(EntityUid Grid, NpcTileDangerKind Kind), HashSet<ProtoId<NpcFactionPrototype>>> Exemptions = new();

        /// <summary>
        ///     Cleared sets from <see cref="Exemptions"/>.
        /// </summary>
        public readonly Stack<HashSet<ProtoId<NpcFactionPrototype>>> SpareExemptions = new();

        /// <summary>
        ///     What it held, and where, at the last rebuild: a sum of hashes, so the order things are found in does not count.
        /// </summary>
        public int Hash;

        public void Clear()
        {
            foreach (var tiles in Tiles.Values)
            {
                Array.Clear(tiles);
                SpareTiles.Push(tiles);
            }

            Tiles.Clear();
            Grids.Clear();

            foreach (var factions in Exemptions.Values)
            {
                factions.Clear();
                SpareExemptions.Push(factions);
            }

            Exemptions.Clear();
        }

        public void Add(EntityUid gridUid, Vector2i tile, NpcTileDangerKind dangers, HashSet<ProtoId<NpcFactionPrototype>>? exemptFactions)
        {
            AddGrid(gridUid, dangers, exemptFactions);

            var origin = GetOrigin(tile);
            var tiles = GetChunk(gridUid, origin);

            tiles[GetTileIndex(tile)].Posed |= dangers;

            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    var near = tile + new Vector2i(x, y);
                    var nearOrigin = GetOrigin(near);

                    // Nearly always the one chunk, and fires come in their hundreds.
                    if (nearOrigin != origin)
                    {
                        origin = nearOrigin;
                        tiles = GetChunk(gridUid, origin);
                    }

                    tiles[GetTileIndex(near)].Near |= dangers;
                }
            }
        }

        private void AddGrid(EntityUid gridUid, NpcTileDangerKind dangers, HashSet<ProtoId<NpcFactionPrototype>>? exemptFactions)
        {
            ref var gridDangers = ref CollectionsMarshal.GetValueRefOrAddDefault(Grids, gridUid, out _);
            gridDangers.Present |= dangers;

            if (exemptFactions == null || exemptFactions.Count == 0)
            {
                gridDangers.Unexempt |= dangers;
                return;
            }

            for (var bit = 1; bit <= byte.MaxValue; bit <<= 1)
            {
                var kind = (NpcTileDangerKind) bit;
                if ((dangers & kind) == 0x0)
                    continue;

                if (Exemptions.TryGetValue((gridUid, kind), out var factions))
                {
                    factions.IntersectWith(exemptFactions);
                    continue;
                }

                factions = SpareExemptions.TryPop(out var spareFactions) ? spareFactions : new HashSet<ProtoId<NpcFactionPrototype>>();
                factions.UnionWith(exemptFactions);
                Exemptions[(gridUid, kind)] = factions;
            }
        }

        private TileDanger[] GetChunk(EntityUid gridUid, Vector2i origin)
        {
            var key = new PathChunkKey(gridUid, origin);

            if (!Tiles.TryGetValue(key, out var tiles))
            {
                tiles = SpareTiles.TryPop(out var spareTiles) ? spareTiles : new TileDanger[ChunkSize * ChunkSize];
                Tiles[key] = tiles;
            }

            return tiles;
        }
    }

    /// <summary>
    ///     <see cref="ImpassableDangers"/>, which every NPC avoids, from <see cref="_impassableDangerSources"/>: rebuilt only
    ///         when one of them arms, disarms, moves or goes, so that an NPC avoiding nothing else costs no more than a look.
    /// </summary>
    private readonly TileDangerLayer _impassableDangers = new();

    /// <summary>
    ///     Every other danger: fires, gas fires, blasts and flashes. Swept for, every <see cref="TileDangerRefreshInterval"/>
    ///         at most, and only when an NPC that avoids one of them asks.
    /// </summary>
    private readonly TileDangerLayer _sweptDangers = new();

    /// <summary>
    ///     Every <see cref="NpcTileDangerComponent"/> posing an <see cref="ImpassableDangers">impassable</see> danger right now.
    ///         Kept by <see cref="SetTileDangers"/> and the component's own startup and shutdown, not by a sweep.
    /// </summary>
    private readonly HashSet<EntityUid> _impassableDangerSources = new();

    /// <summary>
    ///     Whether <see cref="_impassableDangers"/> is out of date with <see cref="_impassableDangerSources"/>.
    /// </summary>
    private bool _impassableDangersDirty;

    private readonly List<(EntityUid Grid, Vector2i Tile)> _gasFires = new();

    private TimeSpan _nextTileDangerRefresh;

    /// <summary>
    ///     How many times <see cref="_sweptDangers"/> has been swept for: fires, blasts and all. For tests.
    /// </summary>
    internal int TileDangerSweeps { get; private set; }

    /// <summary>
    ///     How many times <see cref="_impassableDangers"/> has been rebuilt. For tests.
    /// </summary>
    internal int ImpassableDangerRebuilds { get; private set; }

    /// <summary>
    ///     Goes up whenever what is dangerous, and where, changes. The same at two moments means a path found between them
    ///         was found knowing all there is to know about the dangers now.
    /// </summary>
    public int TileDangerVersion { get; private set; }

    /// <summary>
    ///     What <paramref name="uid"/> steers clear of, of what there is on its grid right now: none, for most NPCs on
    ///         most grids, or if there is no danger on its grid at all.
    /// </summary>
    public NpcTileDangerKind GetAvoidedDangers(EntityUid uid)
    {
        var avoided = AlwaysAvoidedDangers;
        if (_avoidsTileDangerQuery.TryComp(uid, out var avoidsTileDangerComponent))
            avoided |= avoidsTileDangerComponent.Dangers;

        RefreshImpassableDangers();

        // Only one that minds what has to be swept for pays for the sweep: most NPCs mind nothing but what is impassable.
        if ((avoided & ~ImpassableDangers) != NpcTileDangerKind.None)
            RefreshTileDangers();

        // Gone altogether is possible too: a plan that waited for one path may ask for the next for an NPC deleted meanwhile.
        if (!EntityManager.TransformQuery.TryComp(uid, out var transformComponent) || transformComponent.GridUid is not { } gridUid)
            return NpcTileDangerKind.None;

        var gridDangers = GetGridDangers(gridUid);
        avoided &= gridDangers.Present;
        if (avoided == NpcTileDangerKind.None)
            return NpcTileDangerKind.None;

        var exemptable = avoided & ~gridDangers.Unexempt;
        if (exemptable != NpcTileDangerKind.None)
            avoided &= ~GetExemptDangers(uid, gridUid, exemptable);

        return WithoutHarmlessFlash(uid, avoided);
    }

    /// <summary>
    ///     Which of <paramref name="candidates"/> every source on <paramref name="gridUid"/> exempts a faction of
    ///         <paramref name="uid"/> from.
    /// </summary>
    private NpcTileDangerKind GetExemptDangers(EntityUid uid, EntityUid gridUid, NpcTileDangerKind candidates)
    {
        if (!_factionMemberQuery.TryComp(uid, out var factionMemberComponent))
            return NpcTileDangerKind.None;

        var exempt = NpcTileDangerKind.None;

        for (var bit = 1; bit <= byte.MaxValue; bit <<= 1)
        {
            var kind = (NpcTileDangerKind) bit;
            if ((candidates & kind) == 0x0)
                continue;

            var layer = (kind & ImpassableDangers) != 0x0 ? _impassableDangers : _sweptDangers;
            if (layer.Exemptions.TryGetValue((gridUid, kind), out var factions) &&
                _npcFactionSystem.IsMemberOfAny((uid, factionMemberComponent), factions))
                exempt |= kind;
        }

        return exempt;
    }

    /// <summary>
    ///     The sorts of danger on <paramref name="gridUid"/>, from both layers.
    /// </summary>
    private GridDangers GetGridDangers(EntityUid gridUid)
    {
        _sweptDangers.Grids.TryGetValue(gridUid, out var gridDangers);

        if (_impassableDangers.Grids.TryGetValue(gridUid, out var impassable))
        {
            gridDangers.Present |= impassable.Present;
            gridDangers.Unexempt |= impassable.Unexempt;
        }

        return gridDangers;
    }

    /// <summary>
    ///     What a tile poses, and what it and the tiles touching it pose, from both layers. Default if nothing.
    /// </summary>
    private TileDanger GetTileDanger(PathChunkKey key, int tileIndex)
    {
        var tileDanger = _sweptDangers.Tiles.TryGetValue(key, out var sweptTiles) ? sweptTiles[tileIndex] : default;

        if (_impassableDangers.Tiles.Count != 0 && _impassableDangers.Tiles.TryGetValue(key, out var impassableTiles))
        {
            tileDanger.Posed |= impassableTiles[tileIndex].Posed;
            tileDanger.Near |= impassableTiles[tileIndex].Near;
        }

        return tileDanger;
    }

    /// <summary>
    ///     Whether walking straight from <paramref name="from"/> to <paramref name="to"/> goes onto, or beside, a tile posing
    ///         what <paramref name="uid"/> avoids. With <paramref name="onlyImpassable"/>, only onto one posing an
    ///         <see cref="ImpassableDangers">impassable</see> danger. For steering, which walks straight at a target it can
    ///         see rather than taking a path, and so must look along the way for itself.
    /// </summary>
    public bool CrossesAvoidedDanger(EntityUid uid, EntityCoordinates from, EntityCoordinates to, bool onlyImpassable = false)
    {
        var dangers = GetAvoidedDangers(uid);
        if (onlyImpassable)
            dangers &= ImpassableDangers;

        if (dangers == NpcTileDangerKind.None ||
            _transform.GetGrid(from) is not { } gridUid ||
            !_mapGridQuery.HasComp(gridUid) ||
            _transform.GetMapId(from) != _transform.GetMapId(to))
            return false;

        var start = _transform.WithEntityId(from, gridUid).Position;
        var end = _transform.WithEntityId(to, gridUid).Position;
        var length = (end - start).Length();

        if (length > CrossingMaxLength)
            return true;

        var samples = Math.Max(1, (int) MathF.Ceiling(length / CrossingSampleSpacing));
        var lastTile = new Vector2i(int.MinValue, int.MinValue);

        for (var i = 0; i <= samples; i++)
        {
            var tile = Vector2.Lerp(start, end, i / (float) samples).Floored();
            if (tile == lastTile)
                continue;

            lastTile = tile;

            var tileDanger = GetTileDanger(new PathChunkKey(gridUid, GetOrigin(tile)), GetTileIndex(tile));
            if (((onlyImpassable ? tileDanger.Posed : tileDanger.Near) & dangers) != 0x0)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether <paramref name="poly"/> is on a tile posing any of <paramref name="dangers"/>.
    /// </summary>
    public bool IsDangerous(PathPoly poly, NpcTileDangerKind dangers)
    {
        return (GetTileDanger(PathChunkKey.Of(poly), poly.TileIndex).Posed & dangers) != 0x0;
    }

    /// <summary>
    ///     Whether <paramref name="coordinates"/> are on a tile posing any of <paramref name="dangers"/>.
    /// </summary>
    public bool IsDangerous(EntityCoordinates coordinates, NpcTileDangerKind dangers)
    {
        return _transform.GetGrid(coordinates) is { } gridUid &&
            _mapGridQuery.TryComp(gridUid, out var mapGridComponent) &&
            IsDangerous(gridUid, _maps.TileIndicesFor(gridUid, mapGridComponent, coordinates), dangers);
    }

    /// <inheritdoc cref="IsDangerous(EntityCoordinates, NpcTileDangerKind)"/>
    public bool IsDangerous(EntityUid gridUid, Vector2i tile, NpcTileDangerKind dangers)
    {
        return (GetTileDanger(new PathChunkKey(gridUid, GetOrigin(tile)), GetTileIndex(tile)).Posed & dangers) != 0x0;
    }

    /// <summary>
    ///     Whether <paramref name="poly"/> is on, or on a tile touching, one posing any of <paramref name="dangers"/>.
    /// </summary>
    public bool IsNearDanger(PathPoly poly, NpcTileDangerKind dangers)
    {
        return (GetTileDanger(PathChunkKey.Of(poly), poly.TileIndex).Near & dangers) != 0x0;
    }

    /// <summary>
    ///     What the tile at <paramref name="coordinates"/> poses, and what it and the tiles touching it pose between them, to
    ///         anyone, for asking about a place rather than on behalf of an NPC that avoids something.
    /// </summary>
    /// <param name="sweep">
    ///     Sweep for fires, blasts and flashes first, if one is due. Without it, those are as of the last sweep: fresh
    ///         whenever an NPC that avoids them has just asked <see cref="GetAvoidedDangers"/>, and nothing else needs them.
    /// </param>
    public (NpcTileDangerKind Posed, NpcTileDangerKind Near) GetDangersAt(EntityCoordinates coordinates, bool sweep = false)
    {
        RefreshImpassableDangers();

        if (sweep)
            RefreshTileDangers();

        if (_transform.GetGrid(coordinates) is not { } gridUid || !_mapGridQuery.TryComp(gridUid, out var mapGridComponent))
            return default;

        var tile = _maps.TileIndicesFor(gridUid, mapGridComponent, coordinates);
        var tileDanger = GetTileDanger(new PathChunkKey(gridUid, GetOrigin(tile)), GetTileIndex(tile));
        return (tileDanger.Posed, tileDanger.Near);
    }

    /// <summary>
    ///     How many times what <paramref name="poly"/> would otherwise cost it costs <paramref name="request"/>.
    /// </summary>
    private float GetDangerCost(PathRequest request, PathPoly poly)
    {
        var tile = GetTileDanger(PathChunkKey.Of(poly), poly.TileIndex);

        var posed = tile.Posed & request.AvoidedDangers;
        if (posed != 0x0)
            return (posed & ImpassableDangers) != 0x0 ? 0f : request.DangerCost; // 0: a wall, as GetTileCost reads it

        // A shock is from touching, not from being near: no room needed.
        return (tile.Near & request.AvoidedDangers & ~ImpassableDangers) != 0x0 ? request.DangerMarginCost : 1f;
    }

    private T WithAvoidedDangers<T>(T request, EntityUid entity) where T : PathRequest
    {
        request.AvoidedDangers = GetAvoidedDangers(entity);

        // Without the component it avoids only what is always avoided, which is impassable: no costs to weigh.
        if (request.AvoidedDangers != NpcTileDangerKind.None &&
            _avoidsTileDangerQuery.TryComp(entity, out var avoidsTileDangerComponent))
        {
            request.DangerCost = avoidsTileDangerComponent.Cost;
            request.DangerMarginCost = avoidsTileDangerComponent.MarginCost;
        }

        return request;
    }

    /// <summary>
    ///     Whether <see cref="RestartIgnoringDangers"/> would change anything: whether <paramref name="request"/> avoids a
    ///         danger that is only a cost. An impassable one is never ignored, so a search that avoids only those has
    ///         nothing to start over without.
    /// </summary>
    private static bool CanRestartIgnoringDangers(PathRequest request)
    {
        return (request.AvoidedDangers & ~ImpassableDangers) != NpcTileDangerKind.None;
    }

    /// <summary>
    ///     Starts <paramref name="request"/>'s search over as if its NPC avoided nothing but what is impassable. Its
    ///         heuristic stands: it never knew of dangers.
    /// </summary>
    private static void RestartIgnoringDangers(AStarPathRequest request, PathPoly startNode)
    {
        request.AvoidedDangers &= ImpassableDangers;
        request.IgnoredDangers = true;
        request.KsSearchedNodes = 0; // a whole node limit for the search again
        request.CostSoFar.Clear();
        request.CameFrom.Clear();
        request.PolyFrontier!.Clear();
        request.PolyFrontier.Add(0.0f, startNode);
        request.CostSoFar[startNode] = 0.0f;
    }

    /// <summary>
    ///     Sets what <paramref name="source"/> poses, keeping the impassable dangers up to date with it: the one way, besides
    ///         adding and removing the component, that a source should start or stop posing one.
    /// </summary>
    public void SetTileDangers(Entity<NpcTileDangerComponent> source, NpcTileDangerKind dangers)
    {
        if (source.Comp.Dangers == dangers)
            return;

        source.Comp.Dangers = dangers;
        UpdateImpassableDangerSource(source);
    }

    /// <summary>
    ///     Makes <paramref name="source"/> pose its dangers on <paramref name="area"/>, tiles of its grid, instead of the tile
    ///         it is on; null puts it back on its own tile. Keeps the impassable dangers up to date with it.
    /// </summary>
    public void SetTileDangerArea(Entity<NpcTileDangerComponent> source, IEnumerable<Vector2i>? area)
    {
        source.Comp.Area = area == null ? null : new List<Vector2i>(area);

        if (_impassableDangerSources.Contains(source.Owner))
            _impassableDangersDirty = true;
    }

    [SubscribeLocalEvent]
    private void OnTileDangerStartup(Entity<NpcTileDangerComponent> source, ref ComponentStartup args)
    {
        UpdateImpassableDangerSource(source);
    }

    [SubscribeLocalEvent]
    private void OnTileDangerShutdown(Entity<NpcTileDangerComponent> source, ref ComponentShutdown args)
    {
        if (_impassableDangerSources.Remove(source.Owner))
            _impassableDangersDirty = true;
    }

    /// <summary>
    ///     A source of an impassable danger that moves takes it with it: a tesla gate is anchored, but can be unanchored and
    ///         dragged off while armed. Only those are looked at; fires are swept for where they are.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnTileDangerMove(Entity<NpcTileDangerComponent> source, ref MoveEvent args)
    {
        if (_impassableDangerSources.Contains(source.Owner))
            _impassableDangersDirty = true;
    }

    private void UpdateImpassableDangerSource(Entity<NpcTileDangerComponent> source)
    {
        var changed = (source.Comp.Dangers & ImpassableDangers) != NpcTileDangerKind.None
            ? _impassableDangerSources.Add(source.Owner)
            : _impassableDangerSources.Remove(source.Owner);

        // Still a source, but of something else impassable: its tile poses something else now.
        _impassableDangersDirty |= changed || _impassableDangerSources.Contains(source.Owner);
    }

    /// <summary>
    ///     Rebuilds the impassable dangers from their sources, if any of them changed since the last time. Nothing is swept
    ///         for: only the sources are looked at, a handful of gates at most.
    /// </summary>
    private void RefreshImpassableDangers()
    {
        if (!_impassableDangersDirty)
            return;

        _impassableDangersDirty = false;
        ImpassableDangerRebuilds++;
        _impassableDangers.Clear();

        var hash = 0;
        foreach (var sourceUid in _impassableDangerSources)
        {
            if (!_tileDangerQuery.TryComp(sourceUid, out var tileDangerComponent))
                continue;

            AddEntityDanger((sourceUid, tileDangerComponent), _impassableDangers, tileDangerComponent.Dangers & ImpassableDangers, ref hash);
        }

        UpdateDangerVersion(_impassableDangers, hash);
    }

    /// <summary>
    ///     Adds what <paramref name="source"/> poses of <paramref name="dangers"/>, on the tile it is on, to
    ///         <paramref name="layer"/> and <paramref name="hash"/>.
    /// </summary>
    private void AddEntityDanger(Entity<NpcTileDangerComponent> source, TileDangerLayer layer, NpcTileDangerKind dangers, ref int hash)
    {
        if (dangers == NpcTileDangerKind.None)
            return;

        var transformComponent = Transform(source.Owner);
        if (transformComponent.GridUid is not { } gridUid || !_mapGridQuery.TryComp(gridUid, out var mapGridComponent))
            return;

        if (source.Comp.Area is { } area)
        {
            foreach (var areaTile in area)
            {
                layer.Add(gridUid, areaTile, dangers, source.Comp.ExemptFactions);
                AddDangerHash(ref hash, gridUid, areaTile, dangers, source.Comp.ExemptFactions);
            }

            return;
        }

        var tile = _maps.TileIndicesFor(gridUid, mapGridComponent, transformComponent.Coordinates);
        layer.Add(gridUid, tile, dangers, source.Comp.ExemptFactions);
        AddDangerHash(ref hash, gridUid, tile, dangers, source.Comp.ExemptFactions);
    }

    private static void AddDangerHash(ref int hash, EntityUid gridUid, Vector2i tile, NpcTileDangerKind dangers, HashSet<ProtoId<NpcFactionPrototype>> exemptFactions)
    {
        hash += HashCode.Combine(gridUid, tile, dangers);

        foreach (var faction in exemptFactions)
        {
            hash += HashCode.Combine(gridUid, tile, faction);
        }
    }

    /// <summary>
    ///     Notes <paramref name="layer"/> as rebuilt with <paramref name="hash"/>, and moves
    ///         <see cref="TileDangerVersion"/> on if that changed what it holds.
    /// </summary>
    private void UpdateDangerVersion(TileDangerLayer layer, int hash)
    {
        if (hash == layer.Hash)
            return;

        layer.Hash = hash;
        TileDangerVersion++;
    }

    /// <summary>
    ///     Works dangers out again right now, whether that is due or not. For tests.
    /// </summary>
    internal void RefreshTileDangersNow()
    {
        _nextTileDangerRefresh = TimeSpan.Zero;
        RefreshImpassableDangers();
        RefreshTileDangers();
    }

    /// <summary>
    ///     Sweeps for every danger that is not impassable, if a sweep is due.
    /// </summary>
    private void RefreshTileDangers()
    {
        var now = _timing.CurTime;
        if (now < _nextTileDangerRefresh)
            return;

        _nextTileDangerRefresh = now + TileDangerRefreshInterval;
        TileDangerSweeps++;
        _sweptDangers.Clear();

        var hash = 0;
        var enumerator = EntityQueryEnumerator<NpcTileDangerComponent>();
        while (enumerator.MoveNext(out var sourceUid, out var tileDangerComponent))
        {
            // Inactive (a tesla gate with no power), or only impassable, which is kept apart.
            AddEntityDanger((sourceUid, tileDangerComponent), _sweptDangers, tileDangerComponent.Dangers & ~ImpassableDangers, ref hash);
        }

        // Gas fires are not entities: they are atmospherics' own, by tile.
        _gasFires.Clear();
        _atmosphereSystem.GetGasFires(_gasFires);

        foreach (var (gridUid, tile) in _gasFires)
        {
            AddTileDanger(gridUid, tile, NpcTileDangerKind.Fire);
            hash += HashCode.Combine(gridUid, tile, NpcTileDangerKind.Fire);
        }

        AddBlastDangers(ref hash);

        UpdateDangerVersion(_sweptDangers, hash);
    }

    /// <summary>
    ///     Adds a swept danger: never an impassable one, which only its sources add.
    /// </summary>
    private void AddTileDanger(EntityUid gridUid, Vector2i tile, NpcTileDangerKind dangers)
    {
        _sweptDangers.Add(gridUid, tile, dangers, exemptFactions: null);
    }

    private static int GetTileIndex(Vector2i tile)
    {
        return MathHelper.Mod(tile.X, ChunkSize) * ChunkSize + MathHelper.Mod(tile.Y, ChunkSize);
    }
}
