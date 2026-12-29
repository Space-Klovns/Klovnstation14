// KS14: added in this fork
using Content.Server._KS14.NPC.Dangers;
using Content.Server._KS14.NPC.Pathfinding;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.NPC.Prototypes;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.NPC.Pathfinding;

// Where the dangers in PathfindingSystem.Klovn.Danger.cs come from: keeping up with their sources, and sweeping for them.
public sealed partial class PathfindingSystem
{
    private static readonly TimeSpan TileDangerRefreshInterval = TimeSpan.FromSeconds(0.5);

    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;

    [Dependency] private EntityQuery<NpcTileDangerComponent> _tileDangerQuery = default!;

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
}
