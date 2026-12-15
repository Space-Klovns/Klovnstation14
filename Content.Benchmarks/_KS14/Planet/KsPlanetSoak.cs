#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Planet;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.UnitTesting;
using Robust.Shared.Timing;
using Stopwatch = System.Diagnostics.Stopwatch;
using Robust.UnitTesting.Pool;

namespace Content.Benchmarks._KS14.Planet;

/// <summary>
///     Long soak runs of the planet system with fake players, reported as tables rather than run through
///         BenchmarkDotNet, which would repeat a ten-minute run many times over.
/// </summary>
/// <remarks>
///     <code>dotnet run -c Release --project Content.Benchmarks -p:OutputPath=&lt;repo&gt;/bin/kstest-bench/ -- ks-planet-soak
///         &lt;walkers|idle|crowd|baseline|rockspawn&gt; [--planets N] [--players N] [--minutes M] [--planet SnowPlanet]</code>
///     <list type="bullet">
///         <item><b>walkers</b>: a planet per player, each walking one way and breaking whatever solid is in front.</item>
///         <item><b>idle</b>: planets with nobody on them.</item>
///         <item><b>crowd</b>: players on one planet, each heading out along its own angle, through the rock.</item>
///         <item><b>baseline</b>: the same tick loop on an empty map, for the harness's own cost.</item>
///         <item><b>rockspawn</b>: what spawning one rock costs, and each of its components' share of it.</item>
///     </list>
///     Tick time is each server tick's wall time, as the harness runs them back to back. A report goes to
///         <c>planet-soak/</c> beside the build, as Markdown and a CSV row per game minute.
/// </remarks>
public static class KsPlanetSoak
{
    private sealed record Options(string Scenario, int Planets, int Players, float Minutes, string Planet);

    private const int RockLagRadius = 12;

    private static readonly ProtoId<DamageTypePrototype> Structural = "Structural";

    /// <summary>
    ///     A body the run moves, and what it last stood on.
    /// </summary>
    private sealed class Body
    {
        public EntityUid Uid;
        public EntityUid Planet;
        public Vector2 Heading;
        public Direction Direction;
    }

    private sealed class Minute
    {
        public int Index;
        public readonly List<double> Ticks = new();
        public long ManagedBytes;
        public long WorkingSetBytes;
        public int Gen0, Gen1, Gen2;
        public int Entities;
        public int RegionsHeld;
        public int RegionsGenerated;
        public long ChunksLoaded;
        public long ChunkLoadsDeferred;
        public int GroundMissingSamples;
        public int GroundSamples;

        /// <summary>
        ///     Tiles within <see cref="RockLagRadius"/> of a player still waiting for their rock or tree, summed over
        ///         samples, and the most seen around one player.
        /// </summary>
        public long RockLagTotal;

        public int RockLagMax;
        public int Broken;
    }

    public static async Task Run(string[] args)
    {
        var options = Parse(args);
        Console.WriteLine($"Planet soak: {options}");

        ProgramShared.PathOffset = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "../../RobustToolbox")) ? "" : "../../../../";
        PoolManager.Startup();

        var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Dirty = true, Destructive = true },
            new ExternalTestContext("PlanetSoak", StreamWriter.Null));
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var planets = entities.System<KsPlanetSystem>();
        var map = entities.System<SharedMapSystem>();
        var transform = entities.System<SharedTransformSystem>();

        server.CfgMan.SetCVar(CVars.NetPVS, true);

        var bodies = new List<Body>();
        var setupWatch = Stopwatch.StartNew();
        var madePlanets = new List<EntityUid>();

        switch (options.Scenario)
        {
            case "walkers":
            {
                var sessions = await server.AddDummySessions(options.Planets);
                await server.WaitPost(() =>
                {
                    var godmode = entities.System<SharedGodmodeSystem>();

                    for (var i = 0; i < options.Planets; i++)
                    {
                        var planet = planets.CreatePlanet(options.Planet, seed: 1000 + i);
                        madePlanets.Add(planet);
                        var mob = entities.SpawnEntity("MobHuman", new EntityCoordinates(planet, new Vector2(0.5f, 0.5f)));
                        godmode.EnableGodmode(mob);
                        server.PlayerMan.SetAttachedEntity(sessions[i], mob);

                        var direction = (Direction) (i % 8);
                        bodies.Add(new Body { Uid = mob, Planet = planet, Direction = direction, Heading = direction.ToVec() });

                        // The mover takes the four keys; a diagonal is two held at once, as a player walks one.
                        var mover = new Entity<InputMoverComponent>(mob, entities.GetComponent<InputMoverComponent>(mob));
                        var heading = direction.ToVec();

                        if (heading.X > 0.1f)
                            entities.System<SharedMoverController>().SetVelocityDirection(mover, Direction.East, subTick: 0, enabled: true);
                        else if (heading.X < -0.1f)
                            entities.System<SharedMoverController>().SetVelocityDirection(mover, Direction.West, subTick: 0, enabled: true);

                        if (heading.Y > 0.1f)
                            entities.System<SharedMoverController>().SetVelocityDirection(mover, Direction.North, subTick: 0, enabled: true);
                        else if (heading.Y < -0.1f)
                            entities.System<SharedMoverController>().SetVelocityDirection(mover, Direction.South, subTick: 0, enabled: true);
                    }
                });
                break;
            }
            case "idle":
                await server.WaitPost(() =>
                {
                    for (var i = 0; i < options.Planets; i++)
                    {
                        madePlanets.Add(planets.CreatePlanet(options.Planet, seed: 2000 + i));
                    }
                });
                break;
            case "crowd":
            {
                var sessions = await server.AddDummySessions(options.Players);
                await server.WaitPost(() =>
                {
                    var planet = planets.CreatePlanet(options.Planet, seed: 3000);
                    madePlanets.Add(planet);

                    for (var i = 0; i < options.Players; i++)
                    {
                        var eye = entities.SpawnEntity(null, new EntityCoordinates(planet, new Vector2(0.5f, 0.5f)));
                        entities.EnsureComponent<EyeComponent>(eye);
                        server.PlayerMan.SetAttachedEntity(sessions[i], eye);

                        var angle = MathF.Tau * i / options.Players;
                        bodies.Add(new Body { Uid = eye, Planet = planet, Heading = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) });
                    }
                });
                break;
            }
            case "baseline":
                await server.WaitPost(() => map.CreateMap(out _));
                break;
            case "rockspawn":
                await RockSpawn(server, entities, map, options);
                await pair.CleanReturnAsync();
                PoolManager.Shutdown();
                return;
            default:
                throw new ArgumentException($"Unknown scenario {options.Scenario}");
        }

        var setup = setupWatch.Elapsed;
        var tickRate = timing.TickRate;
        var ticksPerMinute = tickRate * 60;
        var totalTicks = (int) (options.Minutes * ticksPerMinute);
        var walkSpeed = 5f / tickRate;
        var minutes = new List<Minute>();
        var current = new Minute { Index = 0 };
        var runWatch = Stopwatch.StartNew();
        var tickWatch = new Stopwatch();
        var broken = 0;
        var structural = server.ProtoMan.Index(Structural);

        for (var tick = 0; tick < totalTicks; tick++)
        {
            // What the fake players do, outside the timed tick.
            if (bodies.Count > 0)
            {
                await server.WaitPost(() =>
                {
                    if (options.Scenario == "crowd")
                    {
                        foreach (var body in bodies)
                        {
                            var position = transform.GetWorldPosition(body.Uid);
                            transform.SetWorldPosition(body.Uid, position + body.Heading * walkSpeed);
                        }
                    }
                    else if (tick % 5 == 0)
                    {
                        broken += BreakAhead(entities, map, transform, bodies, structural);
                    }

                    if (tick % 30 == 0)
                    {
                        foreach (var body in bodies)
                        {
                            current.GroundSamples++;

                            if (!HasGround(entities, map, transform, body))
                                current.GroundMissingSamples++;

                            var position = transform.GetWorldPosition(body.Uid);
                            var lag = planets.CountUnfilled(body.Planet, new Vector2i((int) MathF.Floor(position.X), (int) MathF.Floor(position.Y)), RockLagRadius);
                            current.RockLagTotal += lag;
                            current.RockLagMax = Math.Max(current.RockLagMax, lag);
                        }
                    }
                });
            }

            tickWatch.Restart();
            await server.WaitRunTicks(1);
            current.Ticks.Add(tickWatch.Elapsed.TotalMilliseconds);

            if ((tick + 1) % ticksPerMinute == 0 || tick == totalTicks - 1)
            {
                await server.WaitPost(() => Sample(current, entities, planets));
                current.Broken = broken;
                minutes.Add(current);
                Console.WriteLine($"  minute {current.Index + 1}: mean {current.Ticks.Average():F2} ms, max {current.Ticks.Max():F1} ms, " +
                                  $"regions {current.RegionsHeld}, {current.ManagedBytes / 1048576f:F0} MB");
                current = new Minute { Index = minutes.Count };
            }
        }

        var real = runWatch.Elapsed;
        var stats = planets.Stats;
        var path = WriteReport(options, minutes, stats, setup, real, tickRate);
        Console.WriteLine($"Report: {path}");

        await pair.CleanReturnAsync();
        PoolManager.Shutdown();
    }

    /// <summary>
    ///     What spawning one rock costs, and how much of it each of its components accounts for: a block of rock spawned
    ///         whole, then again with one component left out at a time, each the median of a few rounds.
    /// </summary>
    private static async Task RockSpawn(
        RobustIntegrationTest.ServerIntegrationInstance server,
        IEntityManager entities,
        SharedMapSystem map,
        Options options)
    {
        const int side = 48;
        const int rounds = 5;
        var proto = server.ProtoMan.Index<EntityPrototype>(options.Planet == "SnowPlanet" ? "WallRockSnow" : options.Planet);
        var names = proto.Components.Keys.Where(n => n != "Transform" && n != "MetaData").OrderBy(n => n).ToList();
        var results = new List<(string Variant, double PerRock, double DeletePerRock)>();
        EntityUid gridUid = default;

        await server.WaitPost(() =>
        {
            var mapUid = map.CreateMap(out var mapId);
            var grid = map.CreateGridEntity(mapId);
            gridUid = grid.Owner;
            var tiles = new List<(Vector2i, Tile)>();
            var floor = server.ResolveDependency<ITileDefinitionManager>()["FloorSnow"].TileId;

            for (var y = 0; y < side; y++)
            {
                for (var x = 0; x < side; x++)
                {
                    tiles.Add((new Vector2i(x, y), new Tile(floor)));
                }
            }

            map.SetTiles(grid.Owner, grid.Comp, tiles);
        });

        // One round of the given variant: spawn the block, let a tick pass, delete it. Milliseconds per rock.
        async Task<(double Spawn, double Delete)> Round(string? leftOut)
        {
            var spawned = new List<EntityUid>();
            double spawnMs = 0, deleteMs = 0;

            await server.WaitPost(() =>
            {
                var grid = entities.GetComponent<MapGridComponent>(gridUid);
                var watch = Stopwatch.StartNew();

                for (var y = 0; y < side; y++)
                {
                    for (var x = 0; x < side; x++)
                    {
                        var coords = map.GridTileToLocal(gridUid, grid, new Vector2i(x, y));
                        var uid = entities.CreateEntityUninitialized(proto.ID, coords);

                        if (leftOut != null && entities.ComponentFactory.TryGetRegistration(leftOut, out var registration))
                            entities.RemoveComponent(uid, registration.Type);

                        entities.InitializeAndStartEntity(uid);
                        spawned.Add(uid);
                    }
                }

                spawnMs = watch.Elapsed.TotalMilliseconds;
            });

            await server.WaitRunTicks(1);

            await server.WaitPost(() =>
            {
                var watch = Stopwatch.StartNew();

                foreach (var uid in spawned)
                {
                    entities.DeleteEntity(uid);
                }

                deleteMs = watch.Elapsed.TotalMilliseconds;
            });

            await server.WaitRunTicks(1);
            return (spawnMs / (side * side), deleteMs / (side * side));
        }

        // Warm up: the first rounds pay for JIT and first-use costs, which belong to no component.
        for (var i = 0; i < 3; i++)
        {
            await Round(null);
        }

        double Median(List<double> values)
        {
            values.Sort();
            return values[values.Count / 2];
        }

        var allWhole = new List<(double Spawn, double Delete)>();

        foreach (var variant in names)
        {
            // The whole rock and the variant in alternate rounds, so drift in the server hits both alike.
            var wholeSpawn = new List<double>();
            var wholeDelete = new List<double>();
            var spawnTimes = new List<double>();
            var deleteTimes = new List<double>();

            for (var round = 0; round < rounds; round++)
            {
                var w = await Round(null);
                wholeSpawn.Add(w.Spawn);
                wholeDelete.Add(w.Delete);
                allWhole.Add(w);

                var v = await Round(variant);
                spawnTimes.Add(v.Spawn);
                deleteTimes.Add(v.Delete);
            }

            var saved = Median(wholeSpawn) - Median(spawnTimes);
            var savedDelete = Median(wholeDelete) - Median(deleteTimes);
            results.Add((variant, saved, savedDelete));
            Console.WriteLine($"  {variant}: saves {saved * 1000:F1} us spawn, {savedDelete * 1000:F1} us delete");
        }

        var wholeSpawnAll = allWhole.Select(w => w.Spawn).ToList();
        var wholeDeleteAll = allWhole.Select(w => w.Delete).ToList();
        results.Insert(0, ("(whole)", Median(wholeSpawnAll), Median(wholeDeleteAll)));

        var whole = results[0];
        var md = new StringBuilder();
        md.AppendLine($"# Rock spawn cost: {proto.ID}");
        md.AppendLine();
        md.AppendLine($"{side * side} rocks a round, median of {rounds} rounds, " +
#if DEBUG
                      "**Debug build: not representative**");
#else
                      "Release build");
#endif
        md.AppendLine();
        md.AppendLine($"Whole rock: **{whole.PerRock * 1000:F1} us** to spawn, **{whole.DeletePerRock * 1000:F1} us** to delete.");
        md.AppendLine();
        md.AppendLine("Each component's share: the whole rock against the rock without it, in alternate rounds, after a warm-up.");
        md.AppendLine();
        md.AppendLine("| Left out | Spawn saved (us) | Delete saved (us) |");
        md.AppendLine("|---|---|---|");

        foreach (var (variant, saved, savedDelete) in results.Skip(1).OrderByDescending(r => r.PerRock))
        {
            md.AppendLine($"| {variant} | {saved * 1000:F1} | {savedDelete * 1000:F1} |");
        }

        md.AppendLine();

        var directory = Path.Combine(AppContext.BaseDirectory, "planet-soak");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"rockspawn-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.md");
        File.WriteAllText(path, md.ToString());
        Console.WriteLine();
        Console.WriteLine(md.ToString());
        Console.WriteLine($"Report: {path}");
    }

    /// <summary>
    ///     Breaks anything solid on the tile in front of each walker, through damage, as a pickaxe would.
    /// </summary>
    private static int BreakAhead(
        IEntityManager entities,
        SharedMapSystem map,
        SharedTransformSystem transform,
        List<Body> bodies,
        DamageTypePrototype structural)
    {
        var damageable = entities.System<DamageableSystem>();
        var broken = 0;
        var damage = new DamageSpecifier(structural, 1000);

        foreach (var body in bodies)
        {
            if (!entities.TryGetComponent<MapGridComponent>(body.Planet, out var grid))
                continue;

            var ahead = transform.GetWorldPosition(body.Uid) + body.Heading * 0.9f;
            var tile = map.WorldToTile(body.Planet, grid, ahead);
            var anchored = map.GetAnchoredEntitiesEnumerator(body.Planet, grid, tile);
            var solid = new List<EntityUid>();

            while (anchored.MoveNext(out var uid))
            {
                if (entities.TryGetComponent<FixturesComponent>(uid.Value, out var fixtures) &&
                    fixtures.Fixtures.Values.Any(f => f.Hard) ||
                    entities.GetComponent<MetaDataComponent>(uid.Value).EntityPrototype?.ID == "FloorLiquidPlasmaEntity")
                {
                    solid.Add(uid.Value);
                }
            }

            foreach (var uid in solid)
            {
                if (entities.HasComponent<DamageableComponent>(uid))
                    damageable.TryChangeDamage(uid, damage, ignoreResistances: true);
                else
                    entities.QueueDeleteEntity(uid);

                broken++;
            }
        }

        return broken;
    }

    private static bool HasGround(IEntityManager entities, SharedMapSystem map, SharedTransformSystem transform, Body body)
    {
        if (!entities.TryGetComponent<MapGridComponent>(body.Planet, out var grid))
            return false;

        var tile = map.WorldToTile(body.Planet, grid, transform.GetWorldPosition(body.Uid));
        return map.TryGetTileRef(body.Planet, grid, tile, out var tileRef) && !tileRef.Tile.IsEmpty;
    }

    private static void Sample(Minute minute, IEntityManager entities, KsPlanetSystem planets)
    {
        minute.ManagedBytes = GC.GetTotalMemory(false);
        minute.WorkingSetBytes = Process.GetCurrentProcess().WorkingSet64;
        minute.Gen0 = GC.CollectionCount(0);
        minute.Gen1 = GC.CollectionCount(1);
        minute.Gen2 = GC.CollectionCount(2);
        minute.Entities = entities.EntityCount;
        minute.RegionsHeld = planets.Stats.RegionsHeld;
        minute.RegionsGenerated = planets.Stats.RegionsGenerated;
        minute.ChunksLoaded = planets.Stats.ChunksLoaded;
        minute.ChunkLoadsDeferred = planets.Stats.ChunkLoadsDeferred;
    }

    private static string WriteReport(
        Options options,
        List<Minute> minutes,
        KsPlanetStats stats,
        TimeSpan setup,
        TimeSpan real,
        int tickRate)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "planet-soak");
        Directory.CreateDirectory(directory);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var basePath = Path.Combine(directory, $"{options.Scenario}-{stamp}");

        var ticks = minutes.SelectMany(m => m.Ticks).OrderBy(t => t).ToList();
        var budget = 1000.0 / tickRate;
        var regionTimes = stats.RegionMilliseconds.OrderBy(t => t).ToList();
        var last = minutes[^1];
        var groundSamples = minutes.Sum(m => m.GroundSamples);
        var groundMissing = minutes.Sum(m => m.GroundMissingSamples);

        string F(double value) => value.ToString("F2", CultureInfo.InvariantCulture);

        var md = new StringBuilder();
        md.AppendLine($"# Planet soak: {options.Scenario}");
        md.AppendLine();
        md.AppendLine($"{options} | {DateTime.Now:yyyy-MM-dd HH:mm} | " +
#if DEBUG
                      "**Debug build: not representative**");
#else
                      "Release build");
#endif
        md.AppendLine();
        md.AppendLine("| | |");
        md.AppendLine("|---|---|");
        md.AppendLine($"| Setup (planets made, players placed) | {F(setup.TotalMilliseconds)} ms |");
        md.AppendLine($"| Game time / real time | {F(ticks.Count / (double) tickRate)} s / {F(real.TotalSeconds)} s |");
        md.AppendLine($"| Tick mean / p50 / p95 / p99 / max | {F(ticks.Average())} / {F(Percentile(ticks, 0.5))} / {F(Percentile(ticks, 0.95))} / {F(Percentile(ticks, 0.99))} / {F(ticks[^1])} ms |");
        md.AppendLine($"| Ticks over the {F(budget)} ms budget | {ticks.Count(t => t > budget)} of {ticks.Count} |");
        md.AppendLine($"| Planet update mean / max (main thread) | {F(stats.StreamingMillisecondsTotal / Math.Max(1, stats.StreamingTicks))} / {F(stats.StreamingMillisecondsMax)} ms |");
        md.AppendLine($"| Regions generated | {stats.RegionsGenerated} |");

        if (regionTimes.Count > 0)
            md.AppendLine($"| Region generation mean / p95 / max (worker) | {F(regionTimes.Average())} / {F(Percentile(regionTimes, 0.95))} / {F(regionTimes[^1])} ms |");

        md.AppendLine($"| Regions held at end / peak | {stats.RegionsHeld} / {stats.RegionsHeldPeak} |");
        md.AppendLine($"| Region request queue peak | {stats.RequestQueuePeak} |");
        md.AppendLine($"| Chunks loaded / unloaded / deferred for a region | {stats.ChunksLoaded} / {stats.ChunksUnloaded} / {stats.ChunkLoadsDeferred} |");

        if (groundSamples > 0)
        {
            md.AppendLine($"| Players standing on unloaded ground | {groundMissing} of {groundSamples} samples |");
            md.AppendLine($"| Rock lag within {RockLagRadius} tiles: mean / worst per player | " +
                          $"{F(minutes.Sum(m => m.RockLagTotal) / (double) groundSamples)} / {minutes.Max(m => m.RockLagMax)} tiles |");
        }

        md.AppendLine($"| Solid things broken | {last.Broken} |");
        md.AppendLine($"| Managed heap / working set at end | {last.ManagedBytes / 1048576f:F0} MB / {last.WorkingSetBytes / 1048576f:F0} MB |");
        md.AppendLine($"| GC gen0 / gen1 / gen2 | {last.Gen0} / {last.Gen1} / {last.Gen2} |");
        md.AppendLine($"| Entities at end | {last.Entities} |");
        md.AppendLine();
        md.AppendLine("## Per game minute");
        md.AppendLine();
        md.AppendLine("| Minute | Tick mean | p99 | Max | Over budget | Regions held | Generated | Chunks loaded | Managed MB | Entities | No ground | Rock lag mean / worst |");
        md.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");

        var csv = new StringBuilder();
        csv.AppendLine("minute,tick_mean_ms,tick_p99_ms,tick_max_ms,ticks_over_budget,regions_held,regions_generated,chunks_loaded,chunk_loads_deferred,managed_mb,working_set_mb,gen0,gen1,gen2,entities,ground_missing,ground_samples,rock_lag_total,rock_lag_max");

        foreach (var minute in minutes)
        {
            var sorted = minute.Ticks.OrderBy(t => t).ToList();
            var over = sorted.Count(t => t > budget);
            md.AppendLine($"| {minute.Index + 1} | {F(sorted.Average())} | {F(Percentile(sorted, 0.99))} | {F(sorted[^1])} | {over} | " +
                          $"{minute.RegionsHeld} | {minute.RegionsGenerated} | {minute.ChunksLoaded} | {minute.ManagedBytes / 1048576f:F0} | " +
                          $"{minute.Entities} | {minute.GroundMissingSamples}/{minute.GroundSamples} | " +
                          $"{F(minute.GroundSamples > 0 ? minute.RockLagTotal / (double) minute.GroundSamples : 0)} / {minute.RockLagMax} |");
            csv.AppendLine(string.Join(",",
                minute.Index + 1,
                F(sorted.Average()),
                F(Percentile(sorted, 0.99)),
                F(sorted[^1]),
                over,
                minute.RegionsHeld,
                minute.RegionsGenerated,
                minute.ChunksLoaded,
                minute.ChunkLoadsDeferred,
                (minute.ManagedBytes / 1048576f).ToString("F1", CultureInfo.InvariantCulture),
                (minute.WorkingSetBytes / 1048576f).ToString("F1", CultureInfo.InvariantCulture),
                minute.Gen0,
                minute.Gen1,
                minute.Gen2,
                minute.Entities,
                minute.GroundMissingSamples,
                minute.GroundSamples,
                minute.RockLagTotal,
                minute.RockLagMax));
        }

        File.WriteAllText(basePath + ".md", md.ToString());
        File.WriteAllText(basePath + ".csv", csv.ToString());
        Console.WriteLine();
        Console.WriteLine(md.ToString());
        return basePath + ".md";
    }

    private static double Percentile(List<double> sorted, double fraction)
    {
        if (sorted.Count == 0)
            return 0;

        var index = (int) Math.Clamp(Math.Ceiling(fraction * sorted.Count) - 1, 0, sorted.Count - 1);
        return sorted[index];
    }

    private static Options Parse(string[] args)
    {
        if (args.Length == 0)
            throw new ArgumentException("Usage: ks-planet-soak <walkers|idle|crowd|baseline> [--planets N] [--players N] [--minutes M] [--planet ID]");

        var scenario = args[0];
        var planets = scenario switch { "idle" => 300, _ => 50 };
        var players = 30;
        var minutes = scenario == "idle" ? 10f : 5f;
        var planet = "SnowPlanet";

        for (var i = 1; i + 1 < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "--planets": planets = int.Parse(args[i + 1], CultureInfo.InvariantCulture); break;
                case "--players": players = int.Parse(args[i + 1], CultureInfo.InvariantCulture); break;
                case "--minutes": minutes = float.Parse(args[i + 1], CultureInfo.InvariantCulture); break;
                case "--planet": planet = args[i + 1]; break;
                default: throw new ArgumentException($"Unknown option {args[i]}");
            }
        }

        return new Options(scenario, planets, players, minutes, planet);
    }
}
