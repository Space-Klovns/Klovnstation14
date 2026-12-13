using System.Collections.Concurrent;
using Robust.Shared.Map;

namespace Content.Server._KS14.Planet;

/// <summary>
///     Counters for profiling planets: what streaming and region generation have cost since the server started.
/// </summary>
public sealed partial class KsPlanetSystem
{
    /// <summary>
    ///     Read-only to everything else: <c>ksplanet info</c> and benchmarks.
    /// </summary>
    public readonly KsPlanetStats Stats = new();

    private readonly System.Diagnostics.Stopwatch _streamWatch = new();

    /// <summary>
    ///     Tiles around a point that should have something standing on them (rock, a tree) which hasn't been put down
    ///         yet, because its chunk isn't loaded or isn't filled that far: what a player would see as missing.
    /// </summary>
    public int CountUnfilled(EntityUid planet, Vector2i centre, int radius)
    {
        if (!_dataQuery.TryComp(planet, out var data) || data.Terrain is not { } terrain)
            return 0;

        var missing = 0;

        for (var y = -radius; y <= radius; y++)
        {
            for (var x = -radius; x <= radius; x++)
            {
                var tile = terrain.WrapTile(centre + new Vector2i(x, y));

                if (!terrain.TryGet(tile, out _, out var entityValue))
                {
                    // Not even its region yet: nothing of it is there.
                    if (terrain.TryGetRegionIndex(tile, out _))
                        missing++;

                    continue;
                }

                if (entityValue == 0)
                    continue;

                var chunk = SharedMapSystem.GetChunkIndices(tile, ChunkSize);

                if (!data.Loaded.TryGetValue(chunk, out var state))
                {
                    missing++;
                    continue;
                }

                var local = tile - chunk * ChunkSize;

                if (local.Y * ChunkSize + local.X >= state.Filled)
                    missing++;
            }
        }

        return missing;
    }

    /// <summary>
    ///     Brings the gauges up to date: regions held now and at their peak.
    /// </summary>
    private void SampleStats()
    {
        var held = 0;

        foreach (var planet in _holding)
        {
            if (_dataQuery.TryComp(planet, out var data) && data.Terrain is { } terrain)
                held += terrain.Regions.Count;
        }

        Stats.RegionsHeld = held;
        Stats.RegionsHeldPeak = Math.Max(Stats.RegionsHeldPeak, held);
        Stats.PlanetsActive = _active.Count;

        // Only the latest are kept, or a long round would hold one for every region it ever built.
        while (Stats.RegionMilliseconds.Count > KsPlanetStats.MaxRegionSamples)
        {
            Stats.RegionMilliseconds.TryDequeue(out _);
        }
    }
}

/// <summary>
///     Running totals of what planets have cost. Counts only ever go up; gauges are as of the last tick.
/// </summary>
public sealed class KsPlanetStats
{
    public int RegionsGenerated;

    public const int MaxRegionSamples = 4096;

    /// <summary>
    ///     Milliseconds each generated region took on its worker, in the order they finished: the latest
    ///         <see cref="MaxRegionSamples"/> of them.
    /// </summary>
    public readonly ConcurrentQueue<double> RegionMilliseconds = new();

    public int RegionsHeld;
    public int RegionsHeldPeak;
    public int RequestQueuePeak;

    public long ChunksLoaded;
    public long ChunksUnloaded;

    /// <summary>
    ///     Chunk loads put off because their region wasn't built yet.
    /// </summary>
    public long ChunkLoadsDeferred;

    public long StreamingTicks;
    public double StreamingMillisecondsTotal;
    public double StreamingMillisecondsMax;

    public int PlanetsActive;
}
