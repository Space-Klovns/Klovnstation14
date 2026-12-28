using System.Numerics;
using Content.Server._KS14.Planet.Generation;
using Content.Server.Decals;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Procedural;
using Content.Server._KS14.Planet.Seams;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Planet;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Ghost;
using Content.Shared.Maps;
using Content.Shared.Tag;
using Robust.Server.Player;
using Robust.Shared;
using Robust.Shared.Collections;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Planet;

/// <summary>
///     Streams a planet's layout in around its loaders: players, what they view, and pins. The work is a tile copy and
///         a few spawns per chunk, under one time budget shared by every planet; a planet nobody is on does nothing.
/// </summary>
public sealed partial class KsPlanetSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private DecalSystem _decals = default!;
    [Dependency] private DungeonSystem _dungeons = default!;
    [Dependency] private KsPlanetMirrorEyeSystem _mirrorEyes = default!;
    [Dependency] private KsPlanetSeamSystem _seams = default!;
    [Dependency] private KsPlanetStraySystem _strays = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private TileSystem _tile = default!;

    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;
    [Dependency] private EntityQuery<KsPlanetDataComponent> _dataQuery = default!;
    [Dependency] private EntityQuery<KsPlanetMirrorEyeComponent> _mirrorQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private static readonly ProtoId<TagPrototype> AllowBiomeLoadingTag = "AllowBiomeLoading";
    private const int ChunkSize = KsPlanetTerrain.ChunkSize;

    /// <summary>
    ///     Tiles past what a loader keeps streamed in that its regions are built ahead: a few seconds' walk.
    /// </summary>
    private const float RegionPrefetch = 32f;

    /// <summary>
    ///     Planets with anything streamed in or wanted. Only these are looked at each tick.
    /// </summary>
    private readonly HashSet<EntityUid> _active = new();

    /// <summary>
    ///     Chunks wanted this tick, by planet, and how near the nearest loader is to each.
    /// </summary>
    private readonly Dictionary<EntityUid, Dictionary<Vector2i, float>> _wanted = new();

    /// <summary>
    ///     Chunks that mustn't start unloading this tick: wanted, or just past it.
    /// </summary>
    private readonly Dictionary<EntityUid, HashSet<Vector2i>> _kept = new();

    private readonly HashSet<EntityUid> _handled = new();
    private readonly List<(EntityUid Planet, Vector2i Chunk, float Distance)> _queue = new();
    private readonly List<(Vector2i, Tile)> _tiles = new();
    private List<Entity<MapGridComponent>> _foreignGrids = new();
    private readonly List<(EntityUid Planet, Vector2i Chunk, TimeSpan Due)> _unload = new();
    private readonly List<(EntityUid Planet, Vector2i Chunk, float Distance)> _filling = new();
    private readonly List<int> _finishedRuins = new();

    /// <summary>
    ///     Chunks unloaded each tick whatever the budget, so unloading always keeps up.
    /// </summary>
    private const int MinUnloadsPerTick = 4;

    /// <summary>
    ///     Tiles filled each tick whatever the budget, and how many between looks at the clock.
    /// </summary>
    private const int MinFillPerTick = 32;

    private const int FillSlice = 8;
    private readonly Stopwatch _stopwatch = new();

    private float _loadRange;
    private float _budget;
    private TimeSpan _unloadDelay;

    private void InitializeStreaming()
    {
        Subs.CVar(_config, CVars.NetMaxUpdateRange, range => _loadRange = GetLoadRange(range), true);
        Subs.CVar(_config, KsCCVars.PlanetStreamBudget, budget => _budget = budget, true);
        Subs.CVar(_config, KsCCVars.PlanetUnloadDelay, delay => _unloadDelay = TimeSpan.FromSeconds(delay), true);
    }

    /// <summary>
    ///     How far around a loader terrain is streamed in, for the range players are sent things in: whole chunks of it.
    /// </summary>
    public static float GetLoadRange(float netRange) => MathF.Ceiling(netRange / ChunkSize) * ChunkSize;

    public bool IsStreamedIn(Entity<KsPlanetDataComponent> planet, Vector2i chunk) => planet.Comp.Loaded.ContainsKey(chunk);

    private void UpdateStreaming()
    {
        _handled.Clear();

        foreach (var chunks in _wanted.Values)
        {
            chunks.Clear();
        }

        foreach (var chunks in _kept.Values)
        {
            chunks.Clear();
        }

        _mirrorEyes.UpdateMirrorEyes();
        GatherLoaders();

        if (_active.Count == 0)
            return;

        // Each of these has the budget to itself, and always makes some progress, so that none can starve the others:
        //      loading once used it all whenever players kept moving, and nothing was ever unloaded.
        _stopwatch.Restart();
        UnloadUnwanted();
        _stopwatch.Restart();
        FillChunks();
        _stopwatch.Restart();
        LoadWanted();
        StartRuins();

        foreach (var planet in _active)
        {
            _strays.WrapStrays(planet);
        }
    }

    #region Loaders

    private void GatherLoaders()
    {
        foreach (var session in _players.Sessions)
        {
            if (session.AttachedEntity is { } attached)
                AddLoader(attached);

            foreach (var viewer in session.ViewSubscriptions)
            {
                AddLoader(viewer);
            }
        }

        // All, paused included: a map before the round starts is paused, and that is when pins are wanted.
        var pinned = AllEntityQuery<KsPlanetDataComponent>();

        while (pinned.MoveNext(out var uid, out var data))
        {
            if (data.Terrain == null || data.Pins.Count == 0)
                continue;

            foreach (var pin in data.Pins)
            {
                AddArea(uid, data.Terrain, new Box2(pin.BottomLeft, pin.TopRight), pin.Center, 0f);
            }
        }
    }

    /// <summary>
    ///     Whether something a player sees through streams terrain in: not a plain ghost, nor the eyes across the seam
    ///         that one is given.
    /// </summary>
    public bool MayLoad(EntityUid uid)
    {
        if (_mirrorQuery.TryComp(uid, out var mirrorComponent))
            return mirrorComponent.LoadsTerrain;

        return !_ghostQuery.HasComp(uid) || _tags.HasTag(uid, AllowBiomeLoadingTag);
    }

    private void AddLoader(EntityUid uid)
    {
        if (!_handled.Add(uid) ||
            !EntityManager.TransformQuery.TryComp(uid, out var xform) ||
            !_dataQuery.TryComp(xform.MapUid, out var data) ||
            data.Terrain == null ||
            !MayLoad(uid))
        {
            return;
        }

        var position = _transform.GetWorldPosition(xform);
        var keep = _loadRange + ChunkSize;
        AddArea(xform.MapUid.Value, data.Terrain, Box2.CenteredAround(position, new Vector2(_loadRange * 2f)), position, keep);
    }

    /// <summary>
    ///     Wants every chunk in an area, and keeps those within <paramref name="keepMargin"/> more of it.
    /// </summary>
    private void AddArea(EntityUid planet, KsPlanetTerrain layout, Box2 area, Vector2 centre, float keepMargin)
    {
        if (!_dataQuery.TryComp(planet, out var data))
            return;

        if (_active.Add(planet))
            Unpause((planet, data));

        if (!_wanted.TryGetValue(planet, out var wanted))
        {
            wanted = new Dictionary<Vector2i, float>();
            _wanted[planet] = wanted;
        }

        if (!_kept.TryGetValue(planet, out var kept))
        {
            kept = new HashSet<Vector2i>();
            _kept[planet] = kept;
        }

        foreach (var chunk in ChunksIn(layout, area.Enlarged(keepMargin)))
        {
            kept.Add(chunk);
        }

        // Regions are wanted further out than chunks, so they are built before their chunks are needed.
        foreach (var chunk in ChunksIn(layout, area.Enlarged(keepMargin + RegionPrefetch)))
        {
            if (!layout.TryGetRegionIndex(chunk * ChunkSize, out var region))
                continue;

            var regionCentre = (Vector2) (layout.Origin + region * KsPlanetRegion.Size) + new Vector2(KsPlanetRegion.Size / 2f);
            WantRegion(planet, data, region, (regionCentre - centre).LengthSquared());
        }

        foreach (var chunk in ChunksIn(layout, area))
        {
            var chunkCentre = (Vector2) (chunk * ChunkSize) + new Vector2(ChunkSize / 2f);
            var distance = (chunkCentre - centre).LengthSquared();

            if (!wanted.TryGetValue(chunk, out var existing) || distance < existing)
                wanted[chunk] = distance;
        }
    }

    /// <summary>
    ///     The planet's chunks an area covers, wrapped back onto the planet if it wraps and clipped to it if not.
    /// </summary>
    private static IEnumerable<Vector2i> ChunksIn(KsPlanetTerrain layout, Box2 area)
    {
        var bottomLeft = new Vector2i((int) MathF.Floor(area.Left / ChunkSize), (int) MathF.Floor(area.Bottom / ChunkSize));
        var topRight = new Vector2i((int) MathF.Floor(area.Right / ChunkSize), (int) MathF.Floor(area.Top / ChunkSize));
        var bounds = layout.Bounds;
        var chunksX = layout.Width / ChunkSize;
        var chunksY = layout.Height / ChunkSize;
        var originX = bounds.Left / ChunkSize;
        var originY = bounds.Bottom / ChunkSize;

        for (var y = bottomLeft.Y; y <= topRight.Y; y++)
        {
            for (var x = bottomLeft.X; x <= topRight.X; x++)
            {
                var cx = x - originX;
                var cy = y - originY;

                if (layout.Wrap)
                {
                    cx = KsPlanetWrap.Mod(cx, chunksX);
                    cy = KsPlanetWrap.Mod(cy, chunksY);
                }
                else if (cx < 0 || cy < 0 || cx >= chunksX || cy >= chunksY)
                {
                    continue;
                }

                yield return new Vector2i(cx + originX, cy + originY);
            }
        }
    }

    #endregion

    #region Load

    private bool OverBudget => _stopwatch.Elapsed.TotalMilliseconds >= _budget;

    private void LoadWanted()
    {
        _queue.Clear();

        foreach (var (planet, wanted) in _wanted)
        {
            if (!_dataQuery.TryComp(planet, out var data))
                continue;

            foreach (var (chunk, distance) in wanted)
            {
                if (!data.Loaded.ContainsKey(chunk))
                    _queue.Add((planet, chunk, distance));
            }
        }

        if (_queue.Count == 0)
            return;

        _queue.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        var loaded = 0;

        foreach (var (planet, chunk, _) in _queue)
        {
            // Always one, so a slow server still gets somewhere.
            if (loaded > 0 && OverBudget)
                break;

            if (TryLoadChunk(planet, chunk))
                loaded++;
        }
    }

    /// <summary>
    ///     Streams in everything pinned, whatever the budget. For the round start, which mustn't find a hole.
    /// </summary>
    private void FlushPins(Entity<KsPlanetDataComponent> planet)
    {
        if (planet.Comp.Terrain is not { } layout)
            return;

        foreach (var pin in planet.Comp.Pins)
        {
            foreach (var chunk in ChunksIn(layout, new Box2(pin.BottomLeft, pin.TopRight)))
            {
                // Only the regions under the start area are built here, if they aren't yet.
                if (layout.TryGetRegionIndex(chunk * ChunkSize, out var region))
                    EnsureRegion(planet, region);

                // One already in may still be only partly filled.
                if (planet.Comp.Loaded.ContainsKey(chunk) || TryLoadChunk(planet, chunk))
                    FillChunk(planet, chunk, budgeted: false);
            }
        }
    }

    private bool TryLoadChunk(EntityUid planet, Vector2i chunk)
    {
        if (!_dataQuery.TryComp(planet, out var data) ||
            data.Terrain is not { } layout ||
            !_gridQuery.TryComp(planet, out var grid) ||
            IsRuinPending(data, layout, chunk) ||
            !layout.TryGetRegionIndex(chunk * ChunkSize, out var regionIndex))
        {
            return false;
        }

        // Not built yet: ask, nearest first, and come back next tick.
        if (!layout.Regions.TryGetValue(regionIndex, out var region))
        {
            RequestRegion(planet, regionIndex, 0f);
            Stats.ChunkLoadsDeferred++;
            return false;
        }

        var state = new KsPlanetChunk();
        data.Loaded[chunk] = state;
        data.Modified.TryGetValue(chunk, out var modified);

        var origin = chunk * ChunkSize;

        // Tiles. One random per chunk picks the variants, so a chunk always comes back the same.
        var variants = new System.Random((int) KsPlanetSurface.Hash(data.Seed, 9001, chunk.X, chunk.Y));
        _tiles.Clear();

        for (var y = 0; y < ChunkSize; y++)
        {
            for (var x = 0; x < ChunkSize; x++)
            {
                var indices = origin + new Vector2i(x, y);

                if (modified?.Contains(indices) == true ||
                    !layout.TryGet(indices, out var tileValue, out _) ||
                    _map.TryGetTileRef(planet, grid, indices, out var existing) && !existing.Tile.IsEmpty)
                {
                    continue;
                }

                var definition = (ContentTileDefinition) _tileDefinitions[layout.TilePalette[tileValue]];
                _tiles.Add((indices, new Tile(definition.TileId, variant: _tile.PickVariant(definition, variants))));
            }
        }

        _map.SetTiles(planet, grid, _tiles);
        _tiles.Clear();

        _seams.OnChunkLoaded((planet, data, grid), layout, chunk);
        Stats.ChunksLoaded++;
        return true;
    }

    /// <summary>
    ///     Puts down what stands on loaded chunks' tiles, nearest the players first, a slice at a time under the budget.
    /// </summary>
    private void FillChunks()
    {
        _filling.Clear();

        foreach (var planet in _active)
        {
            if (!_dataQuery.TryComp(planet, out var data))
                continue;

            _wanted.TryGetValue(planet, out var wanted);

            foreach (var (chunk, state) in data.Loaded)
            {
                if (state.Complete)
                    continue;

                var distance = wanted != null && wanted.TryGetValue(chunk, out var d) ? d : float.MaxValue;
                _filling.Add((planet, chunk, distance));
            }
        }

        if (_filling.Count == 0)
            return;

        _filling.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        var filled = 0;

        foreach (var (planet, chunk, _) in _filling)
        {
            if (filled >= MinFillPerTick && OverBudget)
                break;

            filled += FillChunk(planet, chunk, budgeted: filled >= MinFillPerTick);
        }
    }

    /// <summary>
    ///     Fills in a loaded chunk: each tile's entity or decals, then the chunk's one-off spawns.
    /// </summary>
    /// <param name="budgeted">Whether to stop once over the budget; the round start fills its chunks whole.</param>
    /// <returns>How many tiles were filled.</returns>
    private int FillChunk(EntityUid planet, Vector2i chunk, bool budgeted)
    {
        if (!_dataQuery.TryComp(planet, out var data) ||
            data.Terrain is not { } layout ||
            !_gridQuery.TryComp(planet, out var grid) ||
            !data.Loaded.TryGetValue(chunk, out var state) ||
            !layout.TryGetRegionIndex(chunk * ChunkSize, out var regionIndex) ||
            !layout.Regions.TryGetValue(regionIndex, out var region))
        {
            return 0;
        }

        var origin = chunk * ChunkSize;
        data.Modified.TryGetValue(chunk, out var modified);
        _foreignGrids.Clear();
        _map.FindGridsIntersecting(planet, new Box2(origin, origin + new Vector2i(ChunkSize, ChunkSize)), ref _foreignGrids, includeMap: false);

        var filled = 0;

        while (state.Filled < ChunkSize * ChunkSize)
        {
            if (budgeted && filled % FillSlice == 0 && filled > 0 && OverBudget)
                return filled;

            var indices = origin + new Vector2i(state.Filled % ChunkSize, state.Filled / ChunkSize);
            state.Filled++;
            filled++;

            // Wherever nothing is already.
            if (modified?.Contains(indices) == true ||
                !layout.TryGet(indices, out var tileValue, out var entityValue) ||
                UnderForeignGrid(indices) ||
                _map.GetAnchoredEntitiesEnumerator(planet, grid, indices).MoveNext(out _))
            {
                continue;
            }

            if (layout.EntityPalette[entityValue] is { } prototype)
            {
                var ent = Spawn(prototype, _map.GridTileToLocal(planet, grid, indices));

                if (EntityManager.TransformQuery.TryComp(ent, out var xform) && !xform.Anchored)
                    _transform.AnchorEntity((ent, xform), (planet, grid), indices);

                state.Entities[ent] = indices;
                continue;
            }

            LoadDecals(planet, data, layout, state, indices, tileValue);
        }

        // One-off spawns, which stay whatever happens to the chunk.
        if (!state.PlacementsDone && region.Placements.TryGetValue(chunk, out var placements))
        {
            foreach (var placement in placements)
            {
                if (data.SpawnedPlacements.Contains(placement.Id) || UnderForeignGrid(placement.Tile))
                    continue;

                data.SpawnedPlacements.Add(placement.Id);
                var ent = EntityManager.CreateEntityUninitialized(placement.Prototype, _map.GridTileToLocal(planet, grid, placement.Tile));

                // Natural mobs are no ghost roles.
                RemComp<GhostTakeoverAvailableComponent>(ent);
                RemComp<GhostRoleComponent>(ent);
                EntityManager.InitializeAndStartEntity(ent);
            }
        }

        state.PlacementsDone = true;
        return filled;
    }

    private void LoadDecals(
        EntityUid planet,
        KsPlanetDataComponent data,
        KsPlanetTerrain layout,
        KsPlanetChunk state,
        Vector2i indices,
        byte tileValue)
    {
        if (data.DecalNoise.Count == 0)
            return;

        var proto = ProtoMan.Index(data.Prototype);
        var tileId = _tileDefinitions[layout.TilePalette[tileValue]].ID;
        var x = indices.X - layout.Origin.X;
        var y = indices.Y - layout.Origin.Y;

        // Last layer first, and the first one that puts anything down is the only one, as with biomes.
        for (var i = proto.Decals.Count - 1; i >= 0; i--)
        {
            var layer = proto.Decals[i];

            if (!layer.AllowedTiles.Contains(tileId))
                continue;

            var noise = data.DecalNoise[i];
            var sign = layer.Invert ? -1f : 1f;

            if (noise.Sample(x, y) * sign < layer.Threshold)
                continue;

            var placed = false;

            for (var dx = 0; dx < layer.Divisions; dx++)
            {
                for (var dy = 0; dy < layer.Divisions; dy++)
                {
                    var offset = new Vector2(dx / layer.Divisions, dy / layer.Divisions);

                    if (noise.SampleRaw(x + offset.X, y + offset.Y) * sign < layer.Threshold)
                        continue;

                    var pick = (int) (KsPlanetSurface.Hash(data.Seed, (i << 16) | (dx << 8) | dy, indices.X, indices.Y) % (uint) layer.Decals.Count);

                    if (!_decals.TryAddDecal(layer.Decals[pick], new EntityCoordinates(planet, indices + offset), out var decal))
                        continue;

                    state.Decals[decal] = indices;
                    placed = true;
                }
            }

            if (placed)
                return;
        }
    }

    /// <summary>
    ///     Whether a tile is under a grid that landed on the planet. Uses the grids found for the chunk being loaded.
    /// </summary>
    private bool UnderForeignGrid(Vector2i indices)
    {
        var world = (Vector2) indices + new Vector2(0.5f);

        foreach (var grid in _foreignGrids)
        {
            var local = _map.WorldToTile(grid, grid.Comp, world);

            if (_map.TryGetTileRef(grid, grid.Comp, local, out var tile) && !tile.Tile.IsEmpty)
                return true;
        }

        return false;
    }

    #endregion

    #region Unload

    private void UnloadUnwanted()
    {
        var now = _timing.CurTime;
        var toRemove = new ValueList<EntityUid>();
        _unload.Clear();

        foreach (var planet in _active)
        {
            if (!_dataQuery.TryComp(planet, out var data) || !_gridQuery.TryComp(planet, out _))
            {
                toRemove.Add(planet);
                continue;
            }

            _kept.TryGetValue(planet, out var kept);

            foreach (var (chunk, state) in data.Loaded)
            {
                if (kept?.Contains(chunk) == true)
                {
                    state.UnloadAt = null;
                    continue;
                }

                state.UnloadAt ??= now + _unloadDelay;

                if (state.UnloadAt <= now)
                    _unload.Add((planet, chunk, state.UnloadAt.Value));
            }
        }

        // Longest due first, across every planet, and always a few: unloading must keep up with loading.
        _unload.Sort((a, b) => a.Due.CompareTo(b.Due));
        var unloaded = 0;

        foreach (var (planet, chunk, _) in _unload)
        {
            if (unloaded >= MinUnloadsPerTick && OverBudget)
                break;

            UnloadChunk((planet, _dataQuery.Comp(planet), _gridQuery.Comp(planet)), chunk);
            unloaded++;
        }

        foreach (var planet in _active)
        {
            if (_dataQuery.TryComp(planet, out var data) &&
                data.Loaded.Count == 0 &&
                (!_kept.TryGetValue(planet, out var kept) || kept.Count == 0))
            {
                toRemove.Add(planet);
            }
        }

        foreach (var planet in toRemove)
        {
            _active.Remove(planet);

            if (_dataQuery.TryComp(planet, out var data))
                TryPauseEmpty((planet, data));
        }
    }

    /// <summary>
    ///     Takes a chunk back out, except what anyone changed: that, and the tile it's on, is flagged modified and left.
    /// </summary>
    private void UnloadChunk(Entity<KsPlanetDataComponent, MapGridComponent> planet, Vector2i chunk)
    {
        var (uid, data, grid) = planet;

        if (!data.Loaded.Remove(chunk, out var state) || data.Terrain is not { } layout)
            return;

        if (!data.Modified.TryGetValue(chunk, out var modified))
            modified = new HashSet<Vector2i>();

        foreach (var (decal, indices) in state.Decals)
        {
            if (!_decals.RemoveDecal(uid, decal))
                modified.Add(indices);
        }

        foreach (var (ent, indices) in state.Entities)
        {
            if (!IsUntouched(uid, grid, ent, indices))
            {
                modified.Add(indices);
                continue;
            }

            Del(ent);
        }

        var origin = chunk * ChunkSize;

        for (var y = 0; y < ChunkSize; y++)
        {
            for (var x = 0; x < ChunkSize; x++)
            {
                var indices = origin + new Vector2i(x, y);

                if (modified.Contains(indices) || !layout.TryGet(indices, out var tileValue, out _))
                    continue;

                if (_map.GetAnchoredEntitiesEnumerator(uid, grid, indices).MoveNext(out _) ||
                    !_map.TryGetTileRef(uid, grid, indices, out var tileRef) ||
                    tileRef.Tile.TypeId != layout.TilePalette[tileValue])
                {
                    modified.Add(indices);
                    continue;
                }

                _tiles.Add((indices, Tile.Empty));
            }
        }

        _map.SetTiles(uid, grid, _tiles);
        _tiles.Clear();

        if (modified.Count > 0)
            data.Modified[chunk] = modified;

        _seams.OnChunkUnloaded((uid, data), layout, chunk);
        Stats.ChunksUnloaded++;
    }

    /// <summary>
    ///     Whether a streamed entity is as it was spawned: still there, anchored where it was put, unharmed.
    /// </summary>
    /// <remarks>
    ///     Not <c>EntityManager.IsDefault</c>: that is false for any prototype listing its own Transform, which every
    ///         rock does, so nothing would ever stream out.
    /// </remarks>
    private bool IsUntouched(EntityUid planet, MapGridComponent grid, EntityUid ent, Vector2i indices)
    {
        if (!EntityManager.TransformQuery.TryComp(ent, out var xform) ||
            !xform.Anchored ||
            xform.GridUid != planet ||
            _map.LocalToTile(planet, grid, xform.Coordinates) != indices)
        {
            return false;
        }

        return !_damageableQuery.TryComp(ent, out var damageable) || _damageable.GetTotalDamage((ent, damageable)) == 0;
    }

    #endregion

    #region Ruins

    private bool IsRuinPending(KsPlanetDataComponent data, KsPlanetTerrain layout, Vector2i chunk)
    {
        if (layout.Ruins.Count == 0)
            return false;

        var box = new Box2i(chunk * ChunkSize, chunk * ChunkSize + new Vector2i(ChunkSize, ChunkSize));

        foreach (var ruin in layout.Ruins)
        {
            if (ruin.Bounds.Intersects(box) &&
                (!data.StartedRuins.Contains(ruin.Id) || data.BuildingRuins.ContainsKey(ruin.Id)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Builds a ruin as soon as a loader is near enough to want it soon, and holds its chunks until it is done.
    /// </summary>
    private void StartRuins()
    {
        foreach (var (planet, kept) in _kept)
        {
            if (!_dataQuery.TryComp(planet, out var data) ||
                data.Terrain is not { Ruins.Count: > 0 } layout ||
                !_gridQuery.TryComp(planet, out var grid))
            {
                continue;
            }

            FinishRuins((planet, data, grid), layout);

            foreach (var ruin in layout.Ruins)
            {
                if (data.StartedRuins.Contains(ruin.Id) || !AnyChunkIn(kept, ruin.Bounds))
                    continue;

                data.StartedRuins.Add(ruin.Id);
                var config = ProtoMan.Index(ProtoMan.Index(ruin.Ruin).Dungeon);
                data.BuildingRuins[ruin.Id] = _dungeons.GenerateDungeonAsync(config, planet, grid, ruin.Centre, ruin.Seed);
            }
        }
    }

    /// <summary>
    ///     Marks every ruin done building as built.
    /// </summary>
    private void FinishRuins(Entity<KsPlanetDataComponent, MapGridComponent> planet, KsPlanetTerrain layout)
    {
        _finishedRuins.Clear();

        foreach (var (id, task) in planet.Comp1.BuildingRuins)
        {
            if (task.IsCompleted)
                _finishedRuins.Add(id);
        }

        foreach (var finished in _finishedRuins)
        {
            MarkRuinBuilt(planet, layout.Ruins[finished]);
        }
    }

    /// <summary>
    ///     Leaves what a ruin built alone from now on.
    /// </summary>
    private void MarkRuinBuilt(Entity<KsPlanetDataComponent, MapGridComponent> planet, KsPlanetRuinPlacement ruin)
    {
        var (uid, data, grid) = planet;
        var task = data.BuildingRuins[ruin.Id];
        data.BuildingRuins.Remove(ruin.Id);

        if (task.Exception is { } exception)
            Log.Error($"Failed to build ruin {ruin.Ruin} on {ToPrettyString(uid)}: {exception}");

        for (var y = ruin.Bounds.Bottom; y < ruin.Bounds.Top; y++)
        {
            for (var x = ruin.Bounds.Left; x < ruin.Bounds.Right; x++)
            {
                var indices = new Vector2i(x, y);

                if (!_map.TryGetTileRef(uid, grid, indices, out var tile) || tile.Tile.IsEmpty)
                    continue;

                var chunk = SharedMapSystem.GetChunkIndices(indices, ChunkSize);

                if (!data.Modified.TryGetValue(chunk, out var modified))
                {
                    modified = new HashSet<Vector2i>();
                    data.Modified[chunk] = modified;
                }

                modified.Add(indices);
            }
        }
    }

    private static bool AnyChunkIn(HashSet<Vector2i> chunks, Box2i bounds)
    {
        for (var y = (int) MathF.Floor(bounds.Bottom / (float) ChunkSize); y * ChunkSize < bounds.Top; y++)
        {
            for (var x = (int) MathF.Floor(bounds.Left / (float) ChunkSize); x * ChunkSize < bounds.Right; x++)
            {
                if (chunks.Contains(new Vector2i(x, y)))
                    return true;
            }
        }

        return false;
    }

    #endregion
}
