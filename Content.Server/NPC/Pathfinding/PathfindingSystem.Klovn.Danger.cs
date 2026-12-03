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
///     Worked out on demand, at most every <see cref="TileDangerRefreshInterval"/>, when an NPC asks what it avoids, so
///         with no NPC about this costs nothing, and otherwise what is burning rather than the size of the map.
///         Read on the search threads, written here: steering, which asks for this, never runs alongside a search.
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

    /// <summary>
    ///     Dangers that are a wall to a path that avoids them, not a cost: no NPC means to cross one, even with no other way.
    ///         It gets no path instead, and its HTN plans something else.
    /// </summary>
    public const NpcTileDangerKind ImpassableDangers = NpcTileDangerKind.Shock;

    /// <summary>
    ///     Dangers every NPC avoids, whether it has <see cref="NpcAvoidsTileDangerComponent"/> or not: walking into one is
    ///         never what any NPC means to do.
    /// </summary>
    public const NpcTileDangerKind AlwaysAvoidedDangers = NpcTileDangerKind.Shock;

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
    ///     Each tile of a chunk, by <see cref="PathPoly.TileIndex"/>. Only chunks with a danger in or next to them. Tiles
    ///         near one are worked out here rather than looked up on the way, as a search reads this far more often.
    /// </summary>
    private readonly Dictionary<PathChunkKey, TileDanger[]> _tileDangers = new();

    /// <summary>
    ///     Cleared arrays from <see cref="_tileDangers"/>, so that a fire burning on does not allocate.
    /// </summary>
    private readonly Stack<TileDanger[]> _spareTileDangers = new();

    private readonly List<(EntityUid Grid, Vector2i Tile)> _gasFires = new();

    /// <summary>
    ///     The sorts of danger on a grid: every one there is, and those with a source that exempts nobody.
    /// </summary>
    private struct GridDangers
    {
        public NpcTileDangerKind Present;
        public NpcTileDangerKind Unexempt;
    }

    /// <summary>
    ///     Each grid with a danger on it.
    /// </summary>
    private readonly Dictionary<EntityUid, GridDangers> _gridDangers = new();

    /// <summary>
    ///     For a sort of danger on a grid whose every source there exempts some factions, the factions they all exempt.
    /// </summary>
    private readonly Dictionary<(EntityUid Grid, NpcTileDangerKind Kind), HashSet<ProtoId<NpcFactionPrototype>>> _dangerExemptions = new();

    /// <summary>
    ///     Cleared sets from <see cref="_dangerExemptions"/>.
    /// </summary>
    private readonly Stack<HashSet<ProtoId<NpcFactionPrototype>>> _spareDangerExemptions = new();

    private TimeSpan _nextTileDangerRefresh;

    /// <summary>
    ///     What was burning, and where, at the last refresh: a sum of hashes, so the order things are found in does not count.
    /// </summary>
    private int _tileDangerHash;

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

        RefreshTileDangers();

        if (Transform(uid).GridUid is not { } gridUid || !_gridDangers.TryGetValue(gridUid, out var gridDangers))
            return NpcTileDangerKind.None;

        avoided &= gridDangers.Present;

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

            if ((candidates & kind) != 0x0 &&
                _dangerExemptions.TryGetValue((gridUid, kind), out var factions) &&
                _npcFactionSystem.IsMemberOfAny((uid, factionMemberComponent), factions))
                exempt |= kind;
        }

        return exempt;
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

            if (!_tileDangers.TryGetValue(new PathChunkKey(gridUid, GetOrigin(tile)), out var tiles))
                continue;

            ref var tileDanger = ref tiles[GetTileIndex(tile)];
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
        return _tileDangers.TryGetValue(PathChunkKey.Of(poly), out var tiles) && (tiles[poly.TileIndex].Posed & dangers) != 0x0;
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
        return _tileDangers.TryGetValue(new PathChunkKey(gridUid, GetOrigin(tile)), out var tiles) &&
            (tiles[GetTileIndex(tile)].Posed & dangers) != 0x0;
    }

    /// <summary>
    ///     Whether <paramref name="poly"/> is on, or on a tile touching, one posing any of <paramref name="dangers"/>.
    /// </summary>
    public bool IsNearDanger(PathPoly poly, NpcTileDangerKind dangers)
    {
        return _tileDangers.TryGetValue(PathChunkKey.Of(poly), out var tiles) && (tiles[poly.TileIndex].Near & dangers) != 0x0;
    }

    /// <summary>
    ///     What the tile at <paramref name="coordinates"/> poses, and what it and the tiles touching it pose between them, to
    ///         anyone, for asking about a place rather than on behalf of an NPC that avoids something.
    /// </summary>
    public (NpcTileDangerKind Posed, NpcTileDangerKind Near) GetDangersAt(EntityCoordinates coordinates)
    {
        RefreshTileDangers();

        if (_transform.GetGrid(coordinates) is not { } gridUid || !_mapGridQuery.TryComp(gridUid, out var mapGridComponent))
            return default;

        var tile = _maps.TileIndicesFor(gridUid, mapGridComponent, coordinates);

        if (!_tileDangers.TryGetValue(new PathChunkKey(gridUid, GetOrigin(tile)), out var tiles))
            return default;

        ref var tileDanger = ref tiles[GetTileIndex(tile)];
        return (tileDanger.Posed, tileDanger.Near);
    }

    /// <summary>
    ///     How many times what <paramref name="poly"/> would otherwise cost it costs <paramref name="request"/>.
    /// </summary>
    private float GetDangerCost(PathRequest request, PathPoly poly)
    {
        if (!_tileDangers.TryGetValue(PathChunkKey.Of(poly), out var tiles))
            return 1f;

        ref var tile = ref tiles[poly.TileIndex];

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
    ///     Works dangers out again right now, whether that is due or not. For tests.
    /// </summary>
    internal void RefreshTileDangersNow()
    {
        _nextTileDangerRefresh = TimeSpan.Zero;
        RefreshTileDangers();
    }

    private void RefreshTileDangers()
    {
        var now = _timing.CurTime;
        if (now < _nextTileDangerRefresh)
            return;

        _nextTileDangerRefresh = now + TileDangerRefreshInterval;

        foreach (var tiles in _tileDangers.Values)
        {
            Array.Clear(tiles);
            _spareTileDangers.Push(tiles);
        }

        _tileDangers.Clear();
        _gridDangers.Clear();

        foreach (var factions in _dangerExemptions.Values)
        {
            factions.Clear();
            _spareDangerExemptions.Push(factions);
        }

        _dangerExemptions.Clear();

        var hash = 0;
        var enumerator = EntityQueryEnumerator<NpcTileDangerComponent, TransformComponent>();
        while (enumerator.MoveNext(out var tileDangerComponent, out var transformComponent))
        {
            // Inactive: a tesla gate with no power.
            if (tileDangerComponent.Dangers == NpcTileDangerKind.None)
                continue;

            if (transformComponent.GridUid is { } gridUid && _mapGridQuery.TryComp(gridUid, out var mapGridComponent))
            {
                var tile = _maps.TileIndicesFor(gridUid, mapGridComponent, transformComponent.Coordinates);
                AddTileDanger(gridUid, tile, tileDangerComponent.Dangers, tileDangerComponent.ExemptFactions);
                hash += HashCode.Combine(gridUid, tile, tileDangerComponent.Dangers);

                foreach (var faction in tileDangerComponent.ExemptFactions)
                {
                    hash += HashCode.Combine(gridUid, tile, faction);
                }
            }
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

        if (hash == _tileDangerHash)
            return;

        _tileDangerHash = hash;
        TileDangerVersion++;
    }

    private void AddTileDanger(
        EntityUid gridUid,
        Vector2i tile,
        NpcTileDangerKind dangers,
        HashSet<ProtoId<NpcFactionPrototype>>? exemptFactions = null)
    {
        AddGridDanger(gridUid, dangers, exemptFactions);

        var origin = GetOrigin(tile);
        var tiles = GetChunkDangers(gridUid, origin);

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
                    tiles = GetChunkDangers(gridUid, origin);
                }

                tiles[GetTileIndex(near)].Near |= dangers;
            }
        }
    }

    private void AddGridDanger(EntityUid gridUid, NpcTileDangerKind dangers, HashSet<ProtoId<NpcFactionPrototype>>? exemptFactions)
    {
        ref var gridDangers = ref CollectionsMarshal.GetValueRefOrAddDefault(_gridDangers, gridUid, out _);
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

            if (_dangerExemptions.TryGetValue((gridUid, kind), out var factions))
            {
                factions.IntersectWith(exemptFactions);
                continue;
            }

            factions = _spareDangerExemptions.TryPop(out var spareFactions) ? spareFactions : new HashSet<ProtoId<NpcFactionPrototype>>();
            factions.UnionWith(exemptFactions);
            _dangerExemptions[(gridUid, kind)] = factions;
        }
    }

    private TileDanger[] GetChunkDangers(EntityUid gridUid, Vector2i origin)
    {
        var key = new PathChunkKey(gridUid, origin);

        if (!_tileDangers.TryGetValue(key, out var tiles))
        {
            tiles = _spareTileDangers.TryPop(out var spareTiles) ? spareTiles : new TileDanger[ChunkSize * ChunkSize];
            _tileDangers[key] = tiles;
        }

        return tiles;
    }

    private static int GetTileIndex(Vector2i tile)
    {
        return MathHelper.Mod(tile.X, ChunkSize) * ChunkSize + MathHelper.Mod(tile.Y, ChunkSize);
    }
}
