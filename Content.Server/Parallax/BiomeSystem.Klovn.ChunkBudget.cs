using System.Diagnostics;
using System.Numerics;
using Content.Shared._KS14.CCVar;
using Content.Shared.Parallax.Biomes;
using Content.Shared.Parallax.Biomes.Markers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.Parallax;

// KS14: partial so chunk generation can be spread over ticks without rewriting upstream's loader.
public sealed partial class BiomeSystem
{
    /// <summary>
    ///     This tick's loader positions per biome, to load the chunk under each at once and order the rest.
    /// </summary>
    private readonly Dictionary<BiomeComponent, List<Vector2>> _ksLoaders = new();

    /// <summary>
    ///     Loader lists not in use, so a tick doesn't allocate one per biome.
    /// </summary>
    private readonly Stack<List<Vector2>> _ksLoaderListPool = new();

    private float _ksChunkBudgetMs;

    private void KsInitializeChunkBudget()
    {
        Subs.CVar(_configManager, KsCCVars.BiomeChunkLoadBudgetMs, value => _ksChunkBudgetMs = value, true);
    }

    private readonly List<(Vector2i Chunk, float DistanceSquared)> _ksPendingChunks = new();

    private void KsNoteLoader(BiomeComponent biome, Vector2 worldPosition)
    {
        if (!_ksLoaders.TryGetValue(biome, out var loaders))
        {
            loaders = _ksLoaderListPool.Count > 0 ? _ksLoaderListPool.Pop() : new List<Vector2>();
            _ksLoaders[biome] = loaders;
        }

        loaders.Add(worldPosition);
    }

    /// <summary>
    ///     <see cref="LoadChunks"/>'s chunk loop under a time budget. Chunks that are not loaded and not under a
    ///         loader are generated nearest first until the budget is spent, and the rest wait for the next tick
    ///         (they stay active while a loader is in range).
    /// </summary>
    private void KsLoadActiveChunks(
        BiomeComponent component,
        EntityUid gridUid,
        MapGridComponent grid,
        HashSet<Vector2i> active,
        int seed)
    {
        _ksLoaders.Remove(component, out var loaders);
        try
        {
            KsLoadActiveChunksFrom(component, gridUid, grid, active, seed, loaders);
        }
        finally
        {
            if (loaders != null)
            {
                loaders.Clear();
                _ksLoaderListPool.Push(loaders);
            }
        }
    }

    /// <summary>
    ///     How many chunks of a marker layer have been built, for tests that need to observe the budget without
    ///         reaching into the component's marker dictionaries.
    /// </summary>
    public int KsCountLoadedMarkers(BiomeComponent component, ProtoId<BiomeMarkerLayerPrototype> layer)
    {
        return component.LoadedMarkers.TryGetValue(layer, out var chunks) ? chunks.Count : 0;
    }

    /// <summary>
    ///     Copies the loaded chunk set into <paramref name="target"/> for tests that watch a budget drain.
    /// </summary>
    public void KsCopyLoadedChunks(BiomeComponent component, HashSet<Vector2i> target)
    {
        target.Clear();
        target.UnionWith(component.LoadedChunks);
    }

    /// <summary>
    ///     Whether the loaded chunk set still matches the copy <paramref name="previous"/>.
    /// </summary>
    public bool KsLoadedChunksMatch(BiomeComponent component, HashSet<Vector2i> previous)
    {
        return component.LoadedChunks.SetEquals(previous);
    }

    /// <summary>
    ///     Returns every loader list to the pool. Called when the tick's loaders are done with, including those of
    ///         biomes that skipped loading.
    /// </summary>
    private void KsReleaseLoaders()
    {
        foreach (var loaders in _ksLoaders.Values)
        {
            loaders.Clear();
            _ksLoaderListPool.Push(loaders);
        }

        _ksLoaders.Clear();
    }

    private void KsLoadActiveChunksFrom(
        BiomeComponent component,
        EntityUid gridUid,
        MapGridComponent grid,
        HashSet<Vector2i> active,
        int seed,
        List<Vector2>? loaders)
    {
        var budgetMs = _ksChunkBudgetMs;

        var watch = Stopwatch.StartNew();
        var loadedUnderLoader = false;
        _ksPendingChunks.Clear();

        foreach (var chunk in active)
        {
            if (component.LoadedChunks.Contains(chunk))
            {
                LoadChunkMarkers(component, gridUid, grid, chunk, seed);
                continue;
            }

            var chunkCenter = new Vector2(chunk.X + ChunkSize / 2f, chunk.Y + ChunkSize / 2f);
            var nearestSquared = float.MaxValue;
            var underLoader = budgetMs <= 0f;

            if (loaders != null)
            {
                foreach (var loader in loaders)
                {
                    nearestSquared = MathF.Min(nearestSquared, (loader - chunkCenter).LengthSquared());

                    var loaderChunk = SharedMapSystem.GetChunkIndices(
                        new Vector2i((int)MathF.Floor(loader.X), (int)MathF.Floor(loader.Y)), ChunkSize) * ChunkSize;
                    if (loaderChunk == chunk)
                        underLoader = true;
                }
            }

            if (underLoader)
            {
                KsLoadOneChunk(component, gridUid, grid, chunk, seed);
                loadedUnderLoader = true;
            }
            else
                _ksPendingChunks.Add((chunk, nearestSquared));
        }

        if (_ksPendingChunks.Count == 0)
            return;

        _ksPendingChunks.Sort((a, b) => a.DistanceSquared.CompareTo(b.DistanceSquared));

        foreach (var (chunk, _) in _ksPendingChunks)
        {
            // Without a loader's chunk to load this tick, one chunk always goes ahead so the queue drains.
            if (watch.Elapsed.TotalMilliseconds >= budgetMs && loadedUnderLoader)
                break;

            KsLoadOneChunk(component, gridUid, grid, chunk, seed);
            loadedUnderLoader = true;
        }
    }

    private void KsLoadOneChunk(BiomeComponent component, EntityUid gridUid, MapGridComponent grid, Vector2i chunk, int seed)
    {
        LoadChunkMarkers(component, gridUid, grid, chunk, seed);

        if (!component.LoadedChunks.Add(chunk))
            return;

        // Load NOW!
        LoadChunk(component, gridUid, grid, chunk, seed);
    }

    /// <summary>
    ///     Whether unloading has used up its share of the tick. Unloading is deferrable at will, since the
    ///         chunks involved are out of every loader's range.
    /// </summary>
    private bool KsUnloadOverBudget(Stopwatch watch)
    {
        var budgetMs = _ksChunkBudgetMs;
        return budgetMs > 0f && watch.Elapsed.TotalMilliseconds >= budgetMs;
    }

    private readonly List<(string Layer, Vector2i Chunk, float DistanceSquared)> _ksUnbuiltMarkers = new();

    /// <summary>
    ///     Marker chunks (ore veins and the like) are large and costly to build, and nothing needs them the
    ///         moment they come into range: the markers spawn into any loaded chunk when they arrive. So only the
    ///         nearest unbuilt one per tick is kept in this tick's set, and the rest are asked for again next tick.
    /// </summary>
    private void KsTrimMarkerChunks(BiomeComponent component)
    {
        if (_ksChunkBudgetMs <= 0f ||
            !_markerChunks.TryGetValue(component, out var markers))
            return;

        _ksLoaders.TryGetValue(component, out var loaders);
        _ksUnbuiltMarkers.Clear();

        foreach (var (layer, chunks) in markers)
        {
            component.LoadedMarkers.TryGetValue(layer, out var built);
            var size = ProtoMan.Index<BiomeMarkerLayerPrototype>(layer).Size;

            foreach (var chunk in chunks)
            {
                if (built != null && built.Contains(chunk))
                    continue;

                var center = new Vector2(chunk.X + size / 2f, chunk.Y + size / 2f);
                var nearestSquared = float.MaxValue;
                if (loaders != null)
                {
                    foreach (var loader in loaders)
                    {
                        nearestSquared = MathF.Min(nearestSquared, (loader - center).LengthSquared());
                    }
                }

                _ksUnbuiltMarkers.Add((layer, chunk, nearestSquared));
            }
        }

        if (_ksUnbuiltMarkers.Count <= 1)
            return;

        var nearest = _ksUnbuiltMarkers[0];
        foreach (var candidate in _ksUnbuiltMarkers)
        {
            if (candidate.DistanceSquared < nearest.DistanceSquared)
                nearest = candidate;
        }

        foreach (var (layer, chunk, _) in _ksUnbuiltMarkers)
        {
            if (layer != nearest.Layer || chunk != nearest.Chunk)
                markers[layer].Remove(chunk);
        }
    }
}
