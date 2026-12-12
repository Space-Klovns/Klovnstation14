using System.Threading;
using System.Threading.Tasks;
using Content.Shared._KS14.CCVar;

namespace Content.Server._KS14.Planet;

/// <summary>
///     Builds planets' regions on workers, nearest the players first, and drops the ones nobody has been near for a while.
///         One queue serves every planet, so the work follows where players are, however many planets there are.
/// </summary>
public sealed partial class KsPlanetSystem
{
    /// <summary>
    ///     Regions wanted this tick, by planet and region, and how near the nearest loader is (squared tiles).
    /// </summary>
    private readonly Dictionary<(EntityUid Planet, Vector2i Region), float> _regionRequests = new();

    private readonly List<((EntityUid Planet, Vector2i Region) Key, float Distance)> _regionQueue = new();
    private readonly List<(EntityUid Planet, Vector2i Region)> _finished = new();
    private readonly List<Vector2i> _evict = new();
    private readonly HashSet<Vector2i> _regionsInUse = new();
    private readonly List<EntityUid> _emptyPlanets = new();

    /// <summary>
    ///     Planets with regions held or being built: the only ones eviction and completion look at.
    /// </summary>
    private readonly HashSet<EntityUid> _holding = new();

    private int _maxJobs;
    private int _runningJobs;
    private TimeSpan _regionTtl;
    private TimeSpan _nextEviction;

    private void InitializeRegions()
    {
        Subs.CVar(_config, KsCCVars.PlanetMaxJobs, value => _maxJobs = Math.Max(1, value), true);
        Subs.CVar(_config, KsCCVars.PlanetRegionTtl, value => _regionTtl = TimeSpan.FromSeconds(value), true);
    }

    /// <summary>
    ///     Asks for a region to be built, unless it is held or being built already.
    /// </summary>
    private void RequestRegion(EntityUid planet, Vector2i region, float distance)
    {
        var key = (planet, region);

        if (!_regionRequests.TryGetValue(key, out var existing) || distance < existing)
            _regionRequests[key] = distance;
    }

    /// <summary>
    ///     Marks a held region as wanted now, or asks for it.
    /// </summary>
    private void WantRegion(EntityUid planet, KsPlanetDataComponent data, Vector2i region, float distance)
    {
        if (data.Terrain is not { } terrain)
            return;

        if (terrain.Regions.ContainsKey(region))
        {
            terrain.LastUsed[region] = _timing.CurTime;
            return;
        }

        RequestRegion(planet, region, distance);
    }

    private void UpdateRegions()
    {
        CollectFinishedRegions();
        StartRequestedRegions();

        if (_timing.CurTime >= _nextEviction)
        {
            _nextEviction = _timing.CurTime + TimeSpan.FromSeconds(1);
            EvictRegions();
        }
    }

    private void CollectFinishedRegions()
    {
        _finished.Clear();
        var running = 0;

        foreach (var planet in _holding)
        {
            if (!_dataQuery.TryComp(planet, out var data))
                continue;

            foreach (var (region, (task, _)) in data.Building)
            {
                if (task.IsCompleted)
                    _finished.Add((planet, region));
                else
                    running++;
            }
        }

        foreach (var (planet, region) in _finished)
        {
            TakeRegion((planet, _dataQuery.Comp(planet)), region);
        }

        _runningJobs = running;
    }

    /// <summary>
    ///     Moves a finished build into the planet's terrain.
    /// </summary>
    private void TakeRegion(Entity<KsPlanetDataComponent> planet, Vector2i region)
    {
        if (!planet.Comp.Building.Remove(region, out var build))
            return;

        build.Cancel.Dispose();

        if (build.Task.IsCanceled || planet.Comp.Terrain is not { } terrain)
            return;

        if (build.Task.Exception is { } exception)
        {
            Log.Error($"Failed to generate region {region} of planet {ToPrettyString(planet)}: {exception}");
            return;
        }

        // It has finished, so this doesn't wait.
#pragma warning disable RA0004
        terrain.Regions[region] = build.Task.Result;
#pragma warning restore RA0004
        terrain.LastUsed[region] = _timing.CurTime;
        Stats.RegionsGenerated++;
    }

    private void StartRequestedRegions()
    {
        if (_regionRequests.Count == 0)
            return;

        _regionQueue.Clear();

        foreach (var (key, distance) in _regionRequests)
        {
            _regionQueue.Add((key, distance));
        }

        _regionRequests.Clear();
        _regionQueue.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        Stats.RequestQueuePeak = Math.Max(Stats.RequestQueuePeak, _regionQueue.Count);

        foreach (var ((planet, region), _) in _regionQueue)
        {
            if (_runningJobs >= _maxJobs)
                break;

            if (!_dataQuery.TryComp(planet, out var data) ||
                data.Generator is not { } generator ||
                data.Terrain is not { } terrain ||
                terrain.Regions.ContainsKey(region) ||
                data.Building.ContainsKey(region))
            {
                continue;
            }

            var cancel = new CancellationTokenSource();
            var token = cancel.Token;
            var stats = Stats;
            data.Building[region] = (Task.Run(() =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var built = generator.Generate(region, token);
                stats.RegionMilliseconds.Enqueue(watch.Elapsed.TotalMilliseconds);
                return built;
            }, token), cancel);
            _holding.Add(planet);
            _runningJobs++;
        }
    }

    /// <summary>
    ///     Makes sure a region is held, building it here and now, or waiting for its build, if it must. For the few
    ///         places that can't wait a tick: the round start, picking a spot on the ground.
    /// </summary>
    private void EnsureRegion(Entity<KsPlanetDataComponent> planet, Vector2i region)
    {
        if (planet.Comp.Terrain is not { } terrain || planet.Comp.Generator is not { } generator)
            return;

        if (terrain.Regions.ContainsKey(region))
            return;

        if (planet.Comp.Building.TryGetValue(region, out var build))
        {
            ((IAsyncResult) build.Task).AsyncWaitHandle.WaitOne();
            TakeRegion(planet, region);

            if (terrain.Regions.ContainsKey(region))
                return;
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        terrain.Regions[region] = generator.Generate(region);
        Stats.RegionMilliseconds.Enqueue(watch.Elapsed.TotalMilliseconds);
        Stats.RegionsGenerated++;
        terrain.LastUsed[region] = _timing.CurTime;
        _holding.Add(planet);
    }

    /// <summary>
    ///     Drops regions that have nothing streamed in from them and haven't been wanted for a while: they are rebuilt
    ///         exactly if they are wanted again.
    /// </summary>
    private void EvictRegions()
    {
        var now = _timing.CurTime;
        _emptyPlanets.Clear();

        foreach (var planet in _holding)
        {
            if (!_dataQuery.TryComp(planet, out var data) || data.Terrain is not { } terrain)
            {
                _emptyPlanets.Add(planet);
                continue;
            }

            _regionsInUse.Clear();

            foreach (var chunk in data.Loaded.Keys)
            {
                if (terrain.TryGetRegionIndex(chunk * ChunkSize, out var region))
                    _regionsInUse.Add(region);
            }

            _evict.Clear();

            foreach (var (region, lastUsed) in terrain.LastUsed)
            {
                if (!_regionsInUse.Contains(region) && now - lastUsed >= _regionTtl)
                    _evict.Add(region);
            }

            foreach (var region in _evict)
            {
                terrain.Regions.Remove(region);
                terrain.LastUsed.Remove(region);
            }

            if (terrain.Regions.Count == 0 && data.Building.Count == 0)
                _emptyPlanets.Add(planet);
        }

        foreach (var planet in _emptyPlanets)
        {
            _holding.Remove(planet);
        }
    }
}
