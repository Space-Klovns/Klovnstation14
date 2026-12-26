#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.Server.NPC.Pathfinding;
using Content.Shared._KS14.CCVar;
using Content.Shared.NPC;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Random;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Benchmarks._KS14.NPC;

/// <summary>
///     The navmesh and path searches on a real station, on their own: what building the whole navmesh costs, what
///         rebuilding a few chunks something moved in costs, and what a fixed set of path requests costs. Also prints a
///         hash of the navmesh, neighbour order included, and of the routes found, which an optimisation that changes
///         no behaviour leaves alone.
/// </summary>
/// <remarks>
///     <code>dotnet Content.Benchmarks.dll ks-pathfinding [Box]</code>
///     Run it with <c>DOTNET_gcServer=1</c>, as the real server does.
/// </remarks>
public static class KsPathfindingBenchmark
{
    private const int Seed = 42;
    private const int Loads = 6;
    private const int RebuildWarmup = 20;
    private const int RebuildIterations = 60;
    private const int SearchWarmup = 4;
    private const int SearchIterations = 12;
    private const int Requests = 200;

    /// <summary>
    ///     Longer than the navmesh's update cooldown.
    /// </summary>
    private const int CooldownTicks = 16;

    private static readonly int[] DirtyMobCounts = [1, 8, 32];

    public static async Task Run(string[] args)
    {
        var mapId = args.Length > 0 ? args[0] : "Box";
        ProgramShared.PathOffset = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "../../RobustToolbox")) ? "" : "../../../../";
        PoolManager.Startup();

        var pair = await PoolManager.GetServerClient(
            new PoolSettings { Connected = false, DummyTicker = true, Dirty = true, Destructive = true },
            new ExternalTestContext("KsPathfindingBenchmark", Console.Out));

        var server = pair.Server;
        var text = new StringBuilder();
        var gridUid = await MeasureFullBuilds(server, mapId, text);
        await MeasureRebuilds(server, gridUid, text);
        await MeasureSearches(server, gridUid, text, hierarchical: true);
        await MeasureSearches(server, gridUid, text, hierarchical: false);

        Console.WriteLine(text.ToString());
        Environment.Exit(0);
    }

    /// <summary>
    ///     Loads the map over and over, timing the one update that builds its whole navmesh. Returns the last load's
    ///         station grid.
    /// </summary>
    private static async Task<EntityUid> MeasureFullBuilds(RobustIntegrationTest.ServerIntegrationInstance server, string mapId, StringBuilder text)
    {
        var path = server.ProtoMan.Index<Shared.Maps.GameMapPrototype>(mapId).MapPath;
        var pathfindingSystem = server.EntMan.System<PathfindingSystem>();
        var samples = new List<Sample>();
        var gridUid = EntityUid.Invalid;
        EntityUid? mapUid = null;

        for (var i = 0; i < Loads; i++)
        {
            await server.WaitPost(() =>
            {
                if (mapUid != null)
                    server.EntMan.DeleteEntity(mapUid.Value);

                pathfindingSystem.PauseUpdating = true;
                server.ResolveDependency<IRobustRandom>().SetSeed(Seed);

                if (!server.EntMan.System<MapLoaderSystem>()
                        .TryLoadMap(path, out var map, out var grids, DeserializationOptions.Default with { InitializeMaps = true }))
                {
                    throw new Exception($"{path} did not load");
                }

                mapUid = map.Value.Owner;
                gridUid = grids.MaxBy(grid => grid.Comp.LocalAABB.Size.LengthSquared()).Owner;
            });

            await server.WaitRunTicks(CooldownTicks);
            samples.Add(await Rebuild(server));
        }

        text.AppendLine($"### ks-pathfinding {mapId}{DebugNote()}");
        text.AppendLine();
        Report(text, "full build", samples.Skip(1).ToList());
        text.AppendLine($"navmesh after the build: {await HashNavmesh(server, gridUid)}");
        return gridUid;
    }

    /// <summary>
    ///     Moves a few closets (mobs are not part of the navmesh) a tile back and forth, timing the update that rebuilds the chunks they are in.
    /// </summary>
    private static async Task MeasureRebuilds(RobustIntegrationTest.ServerIntegrationInstance server, EntityUid gridUid, StringBuilder text)
    {
        var pathfindingSystem = server.EntMan.System<PathfindingSystem>();
        var closets = new List<(EntityUid Uid, Vector2 Position)>();

        foreach (var count in DirtyMobCounts)
        {
            await server.WaitPost(() =>
            {
                var positions = GetOpenPositions(server.EntMan, gridUid)
                    .GroupBy(position => ((int) MathF.Floor(position.X / 8), (int) MathF.Floor(position.Y / 8)))
                    .Select(chunk => chunk.ElementAt(chunk.Count() / 2))
                    .ToList();

                while (closets.Count < count)
                {
                    var position = positions[closets.Count * positions.Count / DirtyMobCounts[^1]];
                    closets.Add((server.EntMan.SpawnEntity("ClosetSteelBase", new EntityCoordinates(gridUid, position)), position));
                }
            });
            await server.WaitRunTicks(90);

            var samples = new List<Sample>();
            for (var i = 0; i < RebuildWarmup + RebuildIterations; i++)
            {
                var offset = new Vector2(i % 2 == 0 ? 1f : 0f, 0f);
                await server.WaitPost(() =>
                {
                    pathfindingSystem.PauseUpdating = true;
                    var transformSystem = server.EntMan.System<SharedTransformSystem>();

                    foreach (var (uid, position) in closets)
                    {
                        transformSystem.SetCoordinates(uid, new EntityCoordinates(gridUid, position + offset));
                    }
                });

                var sample = await Rebuild(server, gridUid);
                if (i >= RebuildWarmup)
                    samples.Add(sample);
            }

            Report(text, $"rebuild, {count} closets moved", samples);
        }

        text.AppendLine($"navmesh after the rebuilds: {await HashNavmesh(server, gridUid)}");

        await server.WaitPost(() =>
        {
            foreach (var (uid, _) in closets)
            {
                server.EntMan.DeleteEntity(uid);
            }
        });
        await server.WaitRunTicks(90);
    }

    private static async Task MeasureSearches(RobustIntegrationTest.ServerIntegrationInstance server, EntityUid gridUid, StringBuilder text, bool hierarchical)
    {
        var pathfindingSystem = server.EntMan.System<PathfindingSystem>();
        var pending = (ICollection) typeof(PathfindingSystem)
            .GetField("_pathRequests", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(pathfindingSystem)!;
        var pairs = new List<(Vector2 From, Vector2 To)>();

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(KsCCVars.NpcPathHierarchical, hierarchical);
            var positions = GetOpenPositions(server.EntMan, gridUid);
            var random = new System.Random(Seed);

            while (pairs.Count < Requests)
            {
                var from = positions[random.Next(positions.Count)];
                var to = positions[random.Next(positions.Count)];

                // Across a few rooms, as NPCs ask.
                if ((from - to).Length() < 60f)
                    pairs.Add((from, to));
            }
        });

        var samples = new List<Sample>();
        var routes = "";
        var found = 0;
        var updates = 0;

        for (var i = 0; i < SearchWarmup + SearchIterations; i++)
        {
            var tasks = new List<Task<PathResultEvent>>(Requests);
            var sample = default(Sample);

            await server.WaitPost(() =>
            {
                var allocated = GC.GetTotalAllocatedBytes(precise: true);
                var watch = Stopwatch.StartNew();

                foreach (var (from, to) in pairs)
                {
                    tasks.Add(pathfindingSystem.GetPath(new EntityCoordinates(gridUid, from),
                        new EntityCoordinates(gridUid, to),
                        0f,
                        PathfindingSystem.PathfindingCollisionLayer,
                        PathfindingSystem.PathfindingCollisionMask,
                        CancellationToken.None,
                        PathFlags.Interact));
                }

                updates = 0;
                while (pending.Count > 0)
                {
                    pathfindingSystem.Update(0f);
                    updates++;
                }

                watch.Stop();
                sample = new Sample(watch.Elapsed.TotalMilliseconds, GC.GetTotalAllocatedBytes(precise: true) - allocated, 0);
            });

            await server.WaitRunTicks(2);
            var results = await Task.WhenAll(tasks);
            found = results.Count(result => result.Result == PathResult.Path);
            routes = Hash(string.Join(';', results.Select(result => result.Result == PathResult.Path
                ? string.Join(' ', result.Path.Select(poly => Format(poly.Box)))
                : result.Result.ToString())));

            if (i >= SearchWarmup)
                samples.Add(sample);
        }

        text.AppendLine($"{Requests} requests, hierarchical {hierarchical}: {F(Median(samples.Select(s => s.Milliseconds)))} ms " +
                        $"(min {F(samples.Min(s => s.Milliseconds))}), {F(Median(samples.Select(s => (double) s.Allocated)) / 1024)} KB, " +
                        $"{found} paths, {updates} updates, routes {routes}");
    }

    /// <summary>
    ///     Lets the navmesh update, which the caller held off, and measures it.
    /// </summary>
    private static async Task<Sample> Rebuild(RobustIntegrationTest.ServerIntegrationInstance server, EntityUid? dueGridUid = null)
    {
        var sample = default(Sample);

        await server.WaitPost(() =>
        {
            var pathfindingSystem = server.EntMan.System<PathfindingSystem>();
            pathfindingSystem.PauseUpdating = false;
            pathfindingSystem.KsLastRebuild = default;
            pathfindingSystem.KsWorstRebuild = default;

            // Due now, whatever the cooldown says: an empty server's clock may not be running.
            if (dueGridUid != null)
                pathfindingSystem.KsMakeRebuildDue(dueGridUid.Value);

            var allocated = GC.GetTotalAllocatedBytes(precise: true);
            var watch = Stopwatch.StartNew();
            pathfindingSystem.Update(0f);
            watch.Stop();

            // The station's rebuild, if other grids had dirty chunks too.
            sample = new Sample(watch.Elapsed.TotalMilliseconds,
                GC.GetTotalAllocatedBytes(precise: true) - allocated,
                pathfindingSystem.KsWorstRebuild.Chunks,
                pathfindingSystem.KsWorstRebuild);
        });

        return sample;
    }

    private static void Report(StringBuilder text, string name, List<Sample> samples)
    {
        text.AppendLine($"{name} ({F(Median(samples.Select(s => (double) s.Chunks)))} chunks): " +
                        $"{F(Median(samples.Select(s => s.Milliseconds)))} ms (min {F(samples.Min(s => s.Milliseconds))}), " +
                        $"{F(Median(samples.Select(s => (double) s.Allocated)) / 1024)} KB; " +
                        $"collect {F(Median(samples.Select(s => s.Stages.Collect.TotalMilliseconds)))}, " +
                        $"breadcrumbs {F(Median(samples.Select(s => s.Stages.Breadcrumbs.TotalMilliseconds)))}, " +
                        $"clear {F(Median(samples.Select(s => s.Stages.Clear.TotalMilliseconds)))}, " +
                        $"navmesh {F(Median(samples.Select(s => s.Stages.Navmesh.TotalMilliseconds)))}, " +
                        $"finish {F(Median(samples.Select(s => s.Stages.Finish.TotalMilliseconds)))} ms");
    }

    /// <summary>
    ///     The centres of the tiles that are one open poly, in a fixed order.
    /// </summary>
    private static List<Vector2> GetOpenPositions(IEntityManager entityManager, EntityUid gridUid)
    {
        var positions = new List<Vector2>();

        foreach (var (_, chunk) in GetChunks(entityManager, gridUid))
        {
            foreach (var polys in chunk.Polygons)
            {
                if (polys.Count == 1 && polys[0].Data is { Flags: PathfindingBreadcrumbFlag.None, CollisionLayer: 0, CollisionMask: 0 })
                    positions.Add(polys[0].Box.Center);
            }
        }

        return positions;
    }

    private static IEnumerable<KeyValuePair<Vector2i, GridPathfindingChunk>> GetChunks(IEntityManager entityManager, EntityUid gridUid)
    {
        return entityManager.GetComponent<GridPathfindingComponent>(gridUid).Chunks.OrderBy(c => c.Key.X).ThenBy(c => c.Key.Y);
    }

    private static async Task<string> HashNavmesh(RobustIntegrationTest.ServerIntegrationInstance server, EntityUid gridUid)
    {
        var builder = new StringBuilder();
        var polyCount = 0;

        await server.WaitPost(() =>
        {
            foreach (var (origin, chunk) in GetChunks(server.EntMan, gridUid))
            {
                builder.Append(origin.ToString());

                foreach (var polys in chunk.Polygons)
                {
                    builder.Append('|');

                    foreach (var poly in polys)
                    {
                        polyCount++;
                        var data = poly.Data;
                        builder.Append($"{Format(poly.Box)} {(int) data.Flags} {data.CollisionLayer} {data.CollisionMask} {F(data.Damage)}:");

                        foreach (var neighbor in poly.Neighbors)
                        {
                            builder.Append(Format(neighbor.Box));
                        }
                    }
                }
            }
        });

        return $"{Hash(builder.ToString())} ({polyCount} polys)";
    }

    private static string Format(Robust.Shared.Maths.Box2 box)
    {
        return string.Create(CultureInfo.InvariantCulture, $"[{box.Left},{box.Bottom},{box.Right},{box.Top}]");
    }

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16];
    }

    private static string DebugNote()
    {
#if DEBUG
        return " (Debug build: not representative)";
#else
        return "";
#endif
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[sorted.Count / 2];
    }

    private static string F(double value)
    {
        return value.ToString("F2", CultureInfo.InvariantCulture);
    }

    private readonly record struct Sample(double Milliseconds, long Allocated, int Chunks, KsNavmeshRebuildStats Stages = default);
}
