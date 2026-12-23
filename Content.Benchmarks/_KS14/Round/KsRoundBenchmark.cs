#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.Server.GameTicking;
using Content.Shared._KS14.CCVar;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Prometheus;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Threading;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Benchmarks._KS14.Round;

/// <summary>
///     Server cost of a busy round: a real station with a full crew that walks, fights, talks, throws and shoots, hostile
///         and passive NPCs, a hull breach and plasma fires. Reports tick time, allocation and GCs, and both per
///         <see cref="EntitySystem"/>.
/// </summary>
/// <remarks>
///     <code>dotnet Content.Benchmarks.dll ks-round [round|mapload] [--map Box] [--players 40] [--layout spread|cluster] [--warmup 1800] [--ticks 3600]
///         [--npc Prototype=count]... [--out file.md] [--profile]</code>
///     <c>--profile</c> prints <c>PROFILE-READY &lt;pid&gt;</c> once warmed up, for a sampling profiler to attach to.
///     Run it with <c>DOTNET_gcServer=1</c>, as the real server does.
/// </remarks>
public static class KsRoundBenchmark
{
    private const int Seed = 42;

    private sealed record Options
    {
        public string Scenario = "round";
        public string Map = "Box";
        public int Players = 40;
        public bool Cluster;
        public int Warmup = 1800;
        public int Ticks = 3600;
        public string? Out;
        public bool Profile;
        public readonly List<(string Prototype, int Count)> Npcs = new();
    }

    public static async Task Run(string[] args)
    {
        var options = Parse(args);
        ProgramShared.PathOffset = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "../../RobustToolbox")) ? "" : "../../../../";
        PoolManager.Startup();

        var pair = await PoolManager.GetServerClient(
            new PoolSettings
            {
                Connected = false,
                InLobby = options.Scenario == "round",
                DummyTicker = options.Scenario != "round",
                AdminLogsEnabled = true,
                ServerLightTree = true, // The KS14 preset has it on.
                Dirty = true,
                Destructive = true,
            },
            new ExternalTestContext("KsRoundBenchmark", Console.Out));

        var report = options.Scenario switch
        {
            "round" => await Round(pair.Server, options),
            "mapload" => await MapLoad(pair.Server, options),
            _ => throw new ArgumentException($"Unknown scenario {options.Scenario}"),
        };

        Console.WriteLine(report);
        if (options.Out != null)
            File.AppendAllText(options.Out, report);

        // The process ends here; returning the pair would only spend time tearing the round down.
        Environment.Exit(0);
    }

    private static async Task<string> MapLoad(RobustIntegrationTest.ServerIntegrationInstance server, Options options)
    {
        const int loads = 6;
        var results = new List<(double Load, double Delete, long Allocated)>();
        var path = server.ProtoMan.Index<Shared.Maps.GameMapPrototype>(options.Map).MapPath;

        for (var i = 0; i < loads; i++)
        {
            await server.WaitPost(() =>
            {
                GC.Collect();
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                if (!server.EntMan.System<MapLoaderSystem>()
                        .TryLoadMap(path, out var map, out _, DeserializationOptions.Default with { InitializeMaps = true }))
                {
                    throw new Exception($"{path} did not load");
                }

                var load = watch.Elapsed.TotalMilliseconds;
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                watch.Restart();
                server.EntMan.DeleteEntity(map.Value.Owner);
                results.Add((load, watch.Elapsed.TotalMilliseconds, allocated));
            });
            await server.WaitRunTicks(5);
        }

        var warm = results.Skip(1).ToList();
        var text = new StringBuilder();
        text.AppendLine($"### mapload {options.Map}");
        text.AppendLine();
        text.AppendLine($"- first (cold) load: {F(results[0].Load)} ms");
        text.AppendLine($"- warm load, median of {warm.Count}: {F(Median(warm.Select(r => r.Load)))} ms, {F(Median(warm.Select(r => (double) r.Allocated)) / 1048576)} MB allocated");
        text.AppendLine($"- delete, median: {F(Median(warm.Select(r => r.Delete)))} ms");
        text.AppendLine();
        return text.ToString();
    }

    private static async Task<string> Round(RobustIntegrationTest.ServerIntegrationInstance server, Options options)
    {
        var ticker = server.EntMan.System<GameTicker>();

        await server.WaitPost(() =>
        {
            server.ResolveDependency<IRobustRandom>().SetSeed(Seed);
            var cfg = server.CfgMan;

            // The pool turns these down or off for tests; put back what a real server runs.
            cfg.SetCVar(CVars.NetPVS, true);
            cfg.SetCVar(CVars.ThreadParallelCount, CVars.ThreadParallelCount.DefaultValue);
            cfg.SetCVar(CVars.NetPvsAsync, CVars.NetPvsAsync.DefaultValue);
            foreach (var cvar in new CVarDef[]
                     {
                         CCVars.MovementMobPushing, CCVars.AdminLogsQueueSendDelay,
                         CCVars.InteractionRateLimitCount, CCVars.InteractionRateLimitPeriod,
                         KsCCVars.AtmosPuddleVacuumDissipationRate, KsCCVars.AtmosPuddleExposedDissipationRate,
                     })
            {
                cfg.SetCVar(cvar.Name, cvar.DefaultValue);
            }

            // ConfigPresets/KS14.
            cfg.SetCVar(KsCCVars.NpcLightDetection, true);
            cfg.SetCVar(CCVars.StorageLimit, 2);
            cfg.SetCVar(CCVars.DeltaPressureDamage, false);
            cfg.SetCVar(KsCCVars.AtmosPumpHeatRecovery, 1f);
            cfg.SetCVar(KsCCVars.AtmosUnpoweredHeatRecovery, 1f);

            // Random events would make two runs different rounds.
            cfg.SetCVar(CCVars.EventsEnabled, false);
            cfg.SetCVar(CCVars.GameMap, options.Map);
            cfg.SetCVar(CCVars.SoftMaxPlayers, options.Players + 10);
        });

        var threading = "";
        await server.WaitPost(() => threading = Threading(server));

        var clients = new KsFakeClients();
        await clients.Connect(server, options.Players);
        var sessions = clients.Sessions;

        double startMs = 0;
        long startAllocated = 0;
        await server.WaitPost(() =>
        {
            ticker.SetGamePreset("Greenshift");
            ticker.ToggleReadyAll(true);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            ticker.StartRound(force: true);
            startMs = watch.Elapsed.TotalMilliseconds;
            startAllocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        });

        if (ticker.RunLevel != GameRunLevel.InRound)
            throw new Exception($"The round did not start: {ticker.RunLevel}");

        var driver = new KsRoundDriver(server.EntMan, sessions, Seed, options.Cluster);
        await server.WaitPost(() => driver.Setup(options.Npcs));

        Probe probe = default!;
        await server.WaitPost(() => probe = new Probe(server, driver, clients));

        await server.WaitRunTicks(options.Warmup);

        if (options.Profile)
        {
            Console.WriteLine($"PROFILE-READY {Environment.ProcessId}");
            await server.WaitRunTicks(options.Ticks);
            return "";
        }

        await server.WaitPost(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        });

        var phasesBefore = await Phases();
        await server.WaitPost(() =>
        {
            var system = server.EntMan.System<Content.Server.NPC.Pathfinding.PathfindingSystem>();
            system.KsWorstRebuild = default;
            system.KsWorstSearchPass = default;
        });
        await server.WaitPost(probe.Start);
        await server.WaitRunTicks(options.Ticks);
        await server.WaitPost(probe.Stop);
        var phases = await Phases();

        var text = new StringBuilder();
        var ticks = probe.Ticks.OrderBy(t => t).ToList();
        var alive = 0;
        await server.WaitPost(() => alive = driver.AliveCount());

        text.AppendLine($"### round {options.Map}, {options.Players} players {(options.Cluster ? "clustered" : "spread")}, {options.Ticks} ticks after {options.Warmup} warm-up");
        text.AppendLine();
#if DEBUG
        text.AppendLine("**Debug build: not representative**");
#endif
        text.AppendLine($"npcs: {string.Join(' ', options.Npcs.Select(n => $"{n.Prototype}={n.Count}"))}  ");
        text.AppendLine($"entities {server.EntMan.EntityCount}, players in game {sessions.Count(s => s.Status == SessionStatus.InGame)}, alive {alive}, " +
                        $"npcs left {driver.NpcCount()}, {threading}, driver actions {driver.Actions}, driver errors {driver.Errors}, server GC {System.Runtime.GCSettings.IsServerGC}");
        if (driver.FirstError != null)
            text.AppendLine($"first driver error: {driver.FirstError}");
        text.AppendLine();
        text.AppendLine("| metric | value |");
        text.AppendLine("|---|---|");
        text.AppendLine($"| round start | {F(startMs)} ms, {F(startAllocated / 1048576.0)} MB |");
        text.AppendLine($"| tick mean | {F(ticks.Average())} ms |");
        text.AppendLine($"| tick p50 / p95 / p99 / max | {F(P(ticks, 0.5))} / {F(P(ticks, 0.95))} / {F(P(ticks, 0.99))} / {F(ticks[^1])} ms |");
        text.AppendLine($"| player input (before the tick) mean | {F(probe.DriverMs / options.Ticks)} ms, {F(probe.DriverBytes / 1024.0 / options.Ticks)} KB |");
        text.AppendLine($"| allocated per tick, main thread | {F(probe.MainBytes / 1024.0 / options.Ticks)} KB |");
        text.AppendLine($"| allocated per tick, whole process | {F(probe.TotalBytes / 1024.0 / options.Ticks)} KB |");
        text.AppendLine($"| GC gen0 / gen1 / gen2 | {probe.Gen[0]} / {probe.Gen[1]} / {probe.Gen[2]}, {F(probe.GcPauseMs)} ms paused |");
        text.AppendLine($"| live heap after a full GC | {F(probe.LiveBytes / 1048576.0)} MB |");
        var states = Math.Max(1, clients.States);
        text.AppendLine($"| GameState allocated per tick | {F(probe.StateAllocated / 1024.0 / options.Ticks)} KB |");
        text.AppendLine($"| state per player per tick, compressed / raw | {F(clients.StateBytes / (double) states)} / {F(clients.RawStateBytes / (double) states)} bytes |");
        text.AppendLine($"| states sent per tick | {F(clients.States / (double) options.Ticks)} |");
        text.AppendLine($"| PVS leave / other messages per tick | {F(clients.LeaveBytes / 1024.0 / options.Ticks)} / {F(clients.OtherBytes / 1024.0 / options.Ticks)} KB |");
        text.AppendLine($"| existing entities dirtied / entities created, per tick | {F(probe.Dirty.Entities / (double) options.Ticks)} / {F(probe.Dirty.Created / (double) options.Ticks)} |");
        text.AppendLine();
        text.AppendLine("Components dirtied per tick: " + string.Join(", ", probe.Dirty.Top(30)
            .Select(c => $"{c.Component.Name.Replace("Component", "")} {F(c.Count / (double) options.Ticks)}")));
        text.AppendLine();
        text.AppendLine("Server phases (ms per tick): " + string.Join(", ", phases
            .Select(p => (p.Key, Ms: (p.Value - phasesBefore.GetValueOrDefault(p.Key)) * 1000 / options.Ticks))
            .Where(p => p.Ms >= 0.005)
            .OrderByDescending(p => p.Ms)
            .Select(p => $"{p.Key} {F(p.Ms)}")));
        text.AppendLine();
        var pathfinding = server.EntMan.System<Content.Server.NPC.Pathfinding.PathfindingSystem>();
        var worst = pathfinding.KsWorstRebuild;
        text.AppendLine($"Pathfinding, worst while measured: rebuild of {worst.Chunks} chunks {F(worst.Total.TotalMilliseconds)} ms " +
                        $"(collect {F(worst.Collect.TotalMilliseconds)}, breadcrumbs {F(worst.Breadcrumbs.TotalMilliseconds)}, clear {F(worst.Clear.TotalMilliseconds)}, " +
                        $"navmesh {F(worst.Navmesh.TotalMilliseconds)}, finish {F(worst.Finish.TotalMilliseconds)}); search pass {F(pathfinding.KsWorstSearchPass.TotalMilliseconds)} ms");
        text.AppendLine();
        text.AppendLine("Systems, main thread only:");
        text.AppendLine();
        text.AppendLine("| system | us/tick | max ms | KB/tick |");
        text.AppendLine("|---|---|---|---|");

        // Whatever is among the costliest by either measure.
        var byTime = probe.Systems.OrderByDescending(s => s.Time).Take(60);
        var byBytes = probe.Systems.OrderByDescending(s => s.Bytes).Take(30);
        foreach (var system in byTime.Union(byBytes).OrderByDescending(s => s.Time))
        {
            text.AppendLine($"| {system.Name} | {F(Ms(system.Time) * 1000 / options.Ticks)} | {F(Ms(system.MaxTime))} | {F(system.Bytes / 1024.0 / options.Ticks)} |");
        }

        text.AppendLine();
        return text.ToString();
    }

    /// <summary>
    ///     Checks that the engine took up a live server's threading, rather than the test pool's single thread and
    ///         sending inside the tick, and says what it runs with.
    /// </summary>
    private static string Threading(RobustIntegrationTest.ServerIntegrationInstance server)
    {
        var systems = server.ResolveDependency<IEntitySystemManager>();
        var type = systems.GetEntitySystemTypes().Single(t => t.FullName == "Robust.Server.GameStates.PvsSystem");
        var pvsAsync = (bool) type.GetField("_async", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(systems.GetEntitySystem(type))!;
        var parallel = server.ResolveDependency<IParallelManager>().ParallelProcessCount;
        if (!pvsAsync || (Environment.ProcessorCount > 1 && parallel <= 1))
            throw new Exception($"Threading settings did not take effect: pvs async {pvsAsync}, parallel count {parallel}");

        return $"cores {Environment.ProcessorCount}, parallel count {parallel}, pvs async {pvsAsync}";
    }

    /// <summary>
    ///     Seconds spent so far in each part of the server's tick, from the engine's own metrics.
    /// </summary>
    private static async Task<Dictionary<string, double>> Phases()
    {
        const string prefix = "robust_server_update_usage_sum{area=\"";
        using var stream = new MemoryStream();
        await Metrics.DefaultRegistry.CollectAndExportAsTextAsync(stream);
        return Encoding.UTF8.GetString(stream.ToArray())
            .Split('\n')
            .Where(line => line.StartsWith(prefix))
            .ToDictionary(line => line[prefix.Length..line.IndexOf("\"}", StringComparison.Ordinal)],
                line => double.Parse(line[(line.LastIndexOf(' ') + 1)..], CultureInfo.InvariantCulture));
    }

    /// <summary>
    ///     Times ticks from inside the server's own thread, and each system by standing in for it in the update order.
    /// </summary>
    internal sealed class Probe
    {
        public readonly List<double> Ticks = new();
        public readonly List<TimedSystem> Systems = new();
        public readonly int[] Gen = new int[3];
        public double DriverMs, GcPauseMs;
        public long DriverBytes, MainBytes, TotalBytes, LiveBytes;

        public readonly KsDirtyCounter Dirty;
        public long StateAllocated;
        public bool Running => _running;
        private readonly KsFakeClients _clients;
        private readonly IGameTiming _timing;
        private readonly KsRoundDriver _driver;
        private bool _running;
        private long _tickStart, _tickBytes, _totalStart;
        private TimeSpan _pauseStart;
        private readonly int[] _genStart = new int[3];

        public Probe(RobustIntegrationTest.ServerIntegrationInstance server, KsRoundDriver driver, KsFakeClients clients)
        {
            _driver = driver;
            _clients = clients;
            _timing = server.ResolveDependency<IGameTiming>();
            Dirty = new KsDirtyCounter(server.EntMan);
            KsStateProxy.Install(server, this);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

            var manager = server.ResolveDependency<IEntitySystemManager>();
            var orderField = typeof(EntitySystemManager).GetField("_updateOrder", flags)!;
            var order = (Array) orderField.GetValue(manager)!;
            var systemField = order.GetType().GetElementType()!.GetField("System", flags)!;
            for (var i = 0; i < order.Length; i++)
            {
                var entry = order.GetValue(i)!;
                var timed = new TimedSystem((IEntitySystem) systemField.GetValue(entry)!);
                systemField.SetValue(entry, timed);
                order.SetValue(entry, i);
                Systems.Add(timed);
            }

            var loop = (IGameLoop) typeof(RobustIntegrationTest.IntegrationInstance).GetField("GameLoop", flags)!.GetValue(server)!;
            loop.Input += (_, _) => BeforeTick();
            loop.Tick += (_, _) => AfterTick();
        }

        private void BeforeTick()
        {
            _clients.Ack(_timing.CurTick);
            Dirty.BeforeTick(_timing.CurTick);

            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            _driver.Tick();
            _tickStart = Stopwatch.GetTimestamp();
            _tickBytes = GC.GetAllocatedBytesForCurrentThread();

            if (!_running)
                return;

            DriverMs += Ms(_tickStart - start);
            DriverBytes += _tickBytes - bytes;
        }

        private void AfterTick()
        {
            if (_running)
            {
                Ticks.Add(Ms(Stopwatch.GetTimestamp() - _tickStart));
                MainBytes += GC.GetAllocatedBytesForCurrentThread() - _tickBytes;
                Dirty.AfterTick();
            }

            _clients.Drain();
        }

        public void Start()
        {
            LiveBytes = GC.GetTotalMemory(false);
            foreach (var system in Systems)
            {
                system.Reset();
            }

            for (var i = 0; i < Gen.Length; i++)
            {
                _genStart[i] = GC.CollectionCount(i);
            }

            _pauseStart = GC.GetTotalPauseDuration();
            _totalStart = GC.GetTotalAllocatedBytes(precise: true);
            _clients.Reset();
            StateAllocated = 0;
            Dirty.Running = true;
            _running = true;
        }

        public void Stop()
        {
            _running = false;
            Dirty.Running = false;
            TotalBytes = GC.GetTotalAllocatedBytes(precise: true) - _totalStart;
            GcPauseMs = (GC.GetTotalPauseDuration() - _pauseStart).TotalMilliseconds;
            for (var i = 0; i < Gen.Length; i++)
            {
                Gen[i] = GC.CollectionCount(i) - _genStart[i];
            }
        }
    }

    internal sealed class TimedSystem(IEntitySystem inner) : IEntitySystem
    {
        public readonly string Name = inner.GetType().FullName!;
        public long Time, MaxTime, Bytes;

        public IEnumerable<Type> UpdatesAfter => inner.UpdatesAfter;
        public IEnumerable<Type> UpdatesBefore => inner.UpdatesBefore;
        public bool UpdatesOutsidePrediction => inner.UpdatesOutsidePrediction;

        public void Initialize() => inner.Initialize();
        public void Shutdown() => inner.Shutdown();
        public void FrameUpdate(float frameTime) => inner.FrameUpdate(frameTime);

        public void Update(float frameTime)
        {
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            inner.Update(frameTime);
            var time = Stopwatch.GetTimestamp() - start;
            Time += time;
            MaxTime = Math.Max(MaxTime, time);
            Bytes += GC.GetAllocatedBytesForCurrentThread() - bytes;
        }

        public void Reset() => Time = MaxTime = Bytes = 0;
    }

    private static Options Parse(string[] args)
    {
        var options = new Options();
        var index = 0;
        if (args.Length > 0 && !args[0].StartsWith("--"))
            options.Scenario = args[index++];

        while (index < args.Length)
        {
            var name = args[index++];
            if (name == "--profile")
            {
                options.Profile = true;
                continue;
            }

            var value = args[index++];
            switch (name)
            {
                case "--map": options.Map = value; break;
                case "--players": options.Players = int.Parse(value); break;
                case "--layout": options.Cluster = value == "cluster"; break;
                case "--warmup": options.Warmup = int.Parse(value); break;
                case "--ticks": options.Ticks = int.Parse(value); break;
                case "--out": options.Out = value; break;
                case "--npc":
                    var parts = value.Split('=');
                    options.Npcs.Add((parts[0], int.Parse(parts[1])));
                    break;
                default: throw new ArgumentException($"Unknown option {name}");
            }
        }

        if (options.Npcs.Count == 0)
            options.Npcs.AddRange([("MobCarp", 10), ("MobXenoRunner", 5), ("MobMonkey", 10), ("MobMouse", 15)]);

        return options;
    }

    private static double Ms(long timestamps) => timestamps * 1000.0 / Stopwatch.Frequency;

    private static double P(List<double> sorted, double percentile) => sorted[(int) Math.Min(sorted.Count - 1, sorted.Count * percentile)];

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[sorted.Count / 2];
    }

    private static string F(double value) => value.ToString("F2", CultureInfo.InvariantCulture);
}
