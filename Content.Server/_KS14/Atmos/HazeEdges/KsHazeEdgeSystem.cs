using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.Fluidmos.Vapor;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Atmos.HazeEdges;

/// <summary>
///     Works out what stops haze around where there is any, from what is airtight there. So anything that blocks air blocks
///         haze without a word about it in its prototype.
/// </summary>
/// <remarks>
///     Looks at a chunk of tiles when haze gets near it, and again only when something airtight in it changes. So a grid
///         without haze is never looked at.
/// </remarks>
public sealed partial class KsHazeEdgeSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<AirtightComponent> _airtightQuery = default!;
    [Dependency] private EntityQuery<KsHazeEdgesComponent> _edgesQuery = default!;
    [Dependency] private EntityQuery<KsHazeEdgeUpkeepComponent> _upkeepQuery = default!;
    [Dependency] private EntityQuery<KsVaporHazeComponent> _hazeQuery = default!;

    /// <summary>
    ///     A chunk's tiles along a side, and one more for what the last ones share their sides with.
    /// </summary>
    private const int BlockedSize = KsVaporHazeChunk.Size + 1;

    private readonly (AtmosDirection Directions, bool Full)[] _blocked = new (AtmosDirection Directions, bool Full)[BlockedSize * BlockedSize];
    private readonly HashSet<Vector2i> _needed = new();

    [SubscribeLocalEvent]
    private void OnAirtightChanged(ref AirtightChanged args)
    {
        MarkStale(args.Position);
        if (args.Airtight.LastPosition != args.Position)
            MarkStale(args.Airtight.LastPosition);
    }

    private void MarkStale((EntityUid Grid, Vector2i Tile) position)
    {
        if (!_edgesQuery.TryComp(position.Grid, out var edgesComponent) || !_upkeepQuery.TryComp(position.Grid, out var upkeepComponent))
            return;

        // The tiles to the west and south hold the sides they share with this one.
        Mark(position.Tile);
        Mark(position.Tile - new Vector2i(1, 0));
        Mark(position.Tile - new Vector2i(0, 1));
        return;

        void Mark(Vector2i tile)
        {
            var index = KsVaporHazeChunk.GetIndex(tile);
            if (edgesComponent.Chunks.ContainsKey(index))
                upkeepComponent.Stale.Add(index);
        }
    }

    /// <summary>
    ///     Only for replays: see <see cref="KsHazeEdgesComponent"/>. They are small and seldom change, so all of them each time.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetState(Entity<KsHazeEdgesComponent> entity, ref ComponentGetState args)
    {
        if (args.ReplayState)
            args.State = new KsHazeEdgesState(new(entity.Comp.Chunks));
    }

    /// <summary>
    ///     Brings every grid up to date with its haze and what is airtight on it.
    /// </summary>
    public void Refresh()
    {
        var query = AllEntityQuery<GasTileOverlayComponent, MapGridComponent>();
        while (query.MoveNext(out var gridUid, out var overlayComponent, out var gridComponent))
        {
            var upkeepComponent = EnsureComp<KsHazeEdgeUpkeepComponent>(gridUid);
            UpdateGasChunks(upkeepComponent, overlayComponent);

            _needed.Clear();
            if (_hazeQuery.TryComp(gridUid, out var hazeComponent))
            {
                foreach (var index in hazeComponent.Chunks.Keys)
                {
                    AddNeeded(index);
                }
            }

            foreach (var index in upkeepComponent.GasChunks)
            {
                AddNeeded(index);
            }

            if (_needed.Count > 0 || _edgesQuery.HasComp(gridUid))
                UpdateEdges((gridUid, gridComponent), upkeepComponent);
        }
    }

    private void UpdateGasChunks(KsHazeEdgeUpkeepComponent upkeepComponent, GasTileOverlayComponent overlayComponent)
    {
        foreach (var (index, chunk) in overlayComponent.Chunks)
        {
            if (chunk.LastUpdate < upkeepComponent.LookedAt)
                continue;

            if (HasVisibleGas(chunk))
                upkeepComponent.GasChunks.Add(index);
            else
                upkeepComponent.GasChunks.Remove(index);
        }

        upkeepComponent.LookedAt = _gameTiming.CurTick;
    }

    private static bool HasVisibleGas(GasOverlayChunk chunk)
    {
        foreach (var tile in chunk.TileData)
        {
            // Null for tiles that were never filled in.
            if (tile.Opacity is not { } opacities)
                continue;

            foreach (var opacity in opacities)
            {
                if (opacity > 0)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     A chunk with haze and those around it, which it fades into.
    /// </summary>
    private void AddNeeded(Vector2i index)
    {
        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                _needed.Add(index + new Vector2i(x, y));
            }
        }
    }

    private void UpdateEdges(Entity<MapGridComponent> grid, KsHazeEdgeUpkeepComponent upkeepComponent)
    {
        var edgesComponent = EnsureComp<KsHazeEdgesComponent>(grid.Owner);
        var changed = false;
        foreach (var index in edgesComponent.Chunks.Keys)
        {
            if (!_needed.Contains(index))
                changed |= edgesComponent.Chunks.Remove(index);
        }

        foreach (var index in _needed)
        {
            var known = edgesComponent.Chunks.TryGetValue(index, out var old);
            if (known && !upkeepComponent.Stale.Contains(index))
                continue;

            var chunk = MakeChunk(grid, index);
            if (known && chunk.HasSameEdges(old!))
                continue;

            edgesComponent.Chunks[index] = chunk;
            changed = true;
        }

        upkeepComponent.Stale.Clear();
        if (changed)
            Dirty(grid.Owner, edgesComponent);
    }

    private KsHazeEdgeChunk MakeChunk(Entity<MapGridComponent> grid, Vector2i index)
    {
        var origin = index * KsVaporHazeChunk.Size;
        for (var i = 0; i < _blocked.Length; i++)
        {
            _blocked[i] = GetBlocked(grid, origin + new Vector2i(i % BlockedSize, i / BlockedSize));
        }

        var chunk = new KsHazeEdgeChunk(index) { LastUpdate = _gameTiming.CurTick };
        for (var tileIndex = 0; tileIndex < KsVaporHazeChunk.Size * KsVaporHazeChunk.Size; tileIndex++)
        {
            var i = tileIndex / KsVaporHazeChunk.Size * BlockedSize + tileIndex % KsVaporHazeChunk.Size;
            var edges = _blocked[i].Full ? KsHazeEdges.Full : KsHazeEdges.None;
            if (IsThinBetween(_blocked[i], _blocked[i + BlockedSize], AtmosDirection.North, AtmosDirection.South))
                edges |= KsHazeEdges.North;

            if (IsThinBetween(_blocked[i], _blocked[i + 1], AtmosDirection.East, AtmosDirection.West))
                edges |= KsHazeEdges.East;

            chunk.Set(tileIndex, edges);
        }

        return chunk;
    }

    /// <summary>
    ///     Whether air is stopped between two tiles without either being filled by what stops it.
    /// </summary>
    private static bool IsThinBetween(
        (AtmosDirection Directions, bool Full) tile,
        (AtmosDirection Directions, bool Full) other,
        AtmosDirection direction,
        AtmosDirection opposite)
    {
        return !tile.Full && !other.Full && (tile.Directions.IsFlagSet(direction) || other.Directions.IsFlagSet(opposite));
    }

    /// <summary>
    ///     As atmos has it, but straight from what is on the tile, as atmos only catches up with a change later.
    /// </summary>
    /// <returns>
    ///     The sides that let no air through, and whether the tile is filled: by one thing that blocks them all, or by several
    ///         that leave no air. A tile with a directional window on each side is not.
    /// </returns>
    private (AtmosDirection Directions, bool Full) GetBlocked(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var directions = AtmosDirection.Invalid;
        var full = false;
        var noAirWhenBlocked = false;
        var enumerator = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
        while (enumerator.MoveNext(out var uid))
        {
            if (!_airtightQuery.TryComp(uid, out var airtightComponent) || !airtightComponent.AirBlocked)
                continue;

            directions |= airtightComponent.AirBlockedDirection;
            full |= airtightComponent.AirBlockedDirection == AtmosDirection.All;
            noAirWhenBlocked |= airtightComponent.NoAirWhenFullyAirBlocked;
        }

        return (directions, full || noAirWhenBlocked && directions == AtmosDirection.All);
    }
}
