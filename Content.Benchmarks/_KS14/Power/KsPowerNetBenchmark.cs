#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Content.IntegrationTests;
using Content.IntegrationTests.Pair;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.Pow3r;
using Content.Shared.CCVar;
using Robust.Shared;
using Robust.Shared.Analyzers;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Utility;

namespace Content.Benchmarks._KS14.Power;

/// <summary>
///     What <see cref="PowerNetSystem.Update"/> costs on a real station, with the network layers cached and with a
///         regroup forced on every update. Reads the power state by reflection, so the same file runs against a build from
///         before a change to the solver.
/// </summary>
[Virtual]
[MemoryDiagnoser]
public class KsPowerNetBenchmark
{
    private const string MapPath = "/Maps/box.yml";

    /// <summary>
    ///     Updates per benchmark call, so the call's own scheduling is a small share of it.
    /// </summary>
    private const int UpdatesPerCall = 30;

    private const float FrameTime = 1f / 30f;

    private static bool _poolStarted;

    private TestPair _pair = default!;
    private PowerNetSystem _powerNetSystem = default!;
    private PowerState _powerState = default!;

    [Params(false, true)]
    public bool Serial;

    [GlobalSetup]
    public void Setup()
    {
        // As in NpcNavigationBenchmark: resources sit four folders up out of process, and none in process.
        ProgramShared.PathOffset = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "../../RobustToolbox")) ? "" : "../../../../";
        if (!_poolStarted)
        {
            PoolManager.Startup();
            _poolStarted = true;
        }

        _pair = PoolManager.GetServerClient(testContext: new ExternalTestContext("Benchmark", StreamWriter.Null)).GetAwaiter().GetResult();
        var server = _pair.Server;
        var entityManager = server.ResolveDependency<IEntityManager>();
        _powerNetSystem = entityManager.System<PowerNetSystem>();
        _powerState = (PowerState) typeof(PowerNetSystem)
            .GetField("_powerState", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(_powerNetSystem)!;

        server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(CCVars.DebugPow3rDisableParallel, Serial);
            var options = DeserializationOptions.Default with { InitializeMaps = true };
            if (!entityManager.System<MapLoaderSystem>().TryLoadMap(new ResPath(MapPath), out _, out _, options))
                throw new Exception("Map load failed");
        }).GetAwaiter().GetResult();

        server.WaitRunTicks(300).GetAwaiter().GetResult();

        server.WaitPost(LogShape).GetAwaiter().GetResult();
    }

    private void LogShape()
    {
        var networks = _powerState.Networks.Values.ToList();
        var empty = networks.Count(network => network.Loads.Count == 0
                                              && network.Supplies.Count == 0
                                              && network.BatteryLoads.Count == 0
                                              && network.BatterySupplies.Count == 0);
        var layers = _powerState.GroupedNets ?? new List<List<PowerState.Network>>();
        Console.WriteLine($"KSPOWER networks={networks.Count} empty={empty} "
                          + $"layers={string.Join(',', layers.Select(layer => layer.Count))} "
                          + $"loads={_powerState.Loads.Count} batteries={_powerState.Batteries.Count} "
                          + $"supplies={_powerState.Supplies.Count}");
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        await _pair.DisposeAsync();
    }

    [Benchmark]
    public async Task SteadyUpdates()
    {
        await _pair.Server.WaitPost(() =>
        {
            for (var i = 0; i < UpdatesPerCall; i++)
            {
                _powerNetSystem.Update(FrameTime);
            }
        });
    }

    [Benchmark]
    public async Task RegroupingUpdates()
    {
        await _pair.Server.WaitPost(() =>
        {
            for (var i = 0; i < UpdatesPerCall; i++)
            {
                _powerState.GroupedNets = null;
                _powerNetSystem.Update(FrameTime);
            }
        });
    }
}
