#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Content.IntegrationTests;
using Content.IntegrationTests.Pair;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared;
using Robust.Shared.Analyzers;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Benchmarks._KS14.Atmos;

/// <summary>
///     What a whole atmos cycle costs on a real station: tiles, pipe nets and every atmos device, run through every
///         processing stage once. Uses only upstream API, so the same file runs against a build from before a change to
///         atmos, for a before-and-after comparison.
/// </summary>
[Virtual]
[MemoryDiagnoser]
public class KsAtmosStationBenchmark
{
    private const string MapPath = "/Maps/box.yml";

    /// <summary>
    ///     Atmos cycles per benchmark call, so the call's own scheduling is a small share of it.
    /// </summary>
    private const int CyclesPerCall = 10;

    private static bool _poolStarted;

    private TestPair _pair = default!;
    private AtmosphereSystem _atmosphereSystem = default!;
    private Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> _station;
    private Entity<MapAtmosphereComponent?> _mapAtmosphere;

    /// <summary>
    ///     The breached room's tiles and the air they held before the breach, put back before every call.
    /// </summary>
    private readonly List<(Vector2i Indices, GasMixture Air)> _room = new();

    private bool _activeTilesLogged;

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
        _atmosphereSystem = entityManager.System<AtmosphereSystem>();

        server.WaitPost(() =>
        {
            // Random spawns on the map would otherwise change how much there is to do from one run to the next.
            server.ResolveDependency<IRobustRandom>().SetSeed(1);
            var options = DeserializationOptions.Default with { InitializeMaps = true };
            if (!entityManager.System<MapLoaderSystem>().TryLoadMap(new ResPath(MapPath), out _, out _, options))
                throw new Exception("Map load failed");
        }).GetAwaiter().GetResult();

        // Let the station's air and pipes settle from their mapped state, as they would early in a round.
        server.WaitRunTicks(300).GetAwaiter().GetResult();

        server.WaitPost(() =>
        {
            var mapSystem = entityManager.System<SharedMapSystem>();
            var bestTileCount = -1;
            var enumerator = entityManager.AllEntityQueryEnumerator<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>();
            while (enumerator.MoveNext(out var gridUid, out var gridAtmosphere, out var overlay, out var mapGrid, out var transform))
            {
                var tileCount = mapSystem.GetAllTiles(gridUid, mapGrid).Count();
                if (tileCount <= bestTileCount)
                    continue;

                bestTileCount = tileCount;
                _station = (gridUid, gridAtmosphere, overlay, mapGrid, transform);
            }

            if (bestTileCount < 0)
                throw new Exception("The map has no grid with an atmosphere.");

            var mapUid = _station.Comp4.MapUid!.Value;
            _mapAtmosphere = (mapUid, entityManager.GetComponentOrNull<MapAtmosphereComponent>(mapUid));
        }).GetAwaiter().GetResult();
    }

    /// <summary>
    ///     As <see cref="Setup"/>, then opens the floor of a pressurised room to space, so that air moves every cycle.
    /// </summary>
    [GlobalSetup(Target = nameof(BreachedRoomCycles))]
    public void SetupBreach()
    {
        Setup();
        _pair.Server.WaitPost(Breach).GetAwaiter().GetResult();
    }

    private void Breach()
    {
        var mapSystem = _pair.Server.ResolveDependency<IEntityManager>().System<SharedMapSystem>();
        var grid = (_station.Owner, _station.Comp3);
        var tiles = mapSystem.GetAllTiles(_station.Owner, _station.Comp3)
            .Select(tile => tile.GridIndices)
            .OrderBy(indices => indices.X)
            .ThenBy(indices => indices.Y);

        foreach (var start in tiles)
        {
            var region = FloodRoom(start);
            if (region.Count is < 80 or > 600)
                continue;

            // Surrounded by its own room on all eight sides, so removing it can't split the grid.
            var members = region.ToHashSet();
            var holes = region.Where(indices => Enumerable.Range(-1, 3)
                    .All(x => Enumerable.Range(-1, 3).All(y => members.Contains(indices + new Vector2i(x, y)))))
                .Take(1)
                .ToList();
            if (holes.Count == 0)
                continue;

            var hole = holes[0];
            foreach (var indices in region)
            {
                if (indices != hole)
                    _room.Add((indices, new GasMixture(TileAir(indices)!)));
            }

            mapSystem.SetTile(grid, hole, Tile.Empty);
            Console.WriteLine($"KSATMOS breached a room of {region.Count} tiles at {hole}");
            return;
        }

        throw new Exception("No room to breach.");
    }

    private GasMixture? TileAir(Vector2i indices, bool excite = false)
    {
        return _atmosphereSystem.GetTileMixture((_station.Owner, _station.Comp1, _station.Comp2), _mapAtmosphere, indices, excite);
    }

    private bool IsRoomTile(Vector2i indices)
    {
        return !_atmosphereSystem.IsTileAirBlocked(_station.Owner, indices, mapGridComp: _station.Comp3)
               && TileAir(indices) is { Immutable: false, TotalMoles: > 50f };
    }

    /// <summary>
    ///     The pressurised, unblocked tiles connected to <paramref name="start"/>, in breadth-first order.
    /// </summary>
    private List<Vector2i> FloodRoom(Vector2i start)
    {
        var region = new List<Vector2i>();
        if (!IsRoomTile(start))
            return region;

        var seen = new HashSet<Vector2i> { start };
        region.Add(start);
        for (var i = 0; i < region.Count && region.Count <= 600; i++)
        {
            foreach (var offset in new[] { Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right })
            {
                var next = region[i] + offset;
                if (seen.Add(next) && IsRoomTile(next))
                    region.Add(next);
            }
        }

        return region;
    }

    [Benchmark]
    public async Task BreachedRoomCycles()
    {
        await _pair.Server.WaitPost(() =>
        {
            foreach (var (indices, air) in _room)
            {
                // A door that closes on the breach leaves its tile without air.
                TileAir(indices, excite: true)?.CopyFrom(air);
            }

            for (var i = 0; i < CyclesPerCall; i++)
            {
                _atmosphereSystem.RunProcessingFull(_station, _mapAtmosphere, _atmosphereSystem.AtmosTime);
            }

            if (!_activeTilesLogged)
            {
                _activeTilesLogged = true;
                Console.WriteLine($"KSATMOS active tiles after a call: {_station.Comp1.ActiveTilesCount}");
            }
        });
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        await _pair.DisposeAsync();
    }

    [Benchmark]
    public async Task StationAtmosCycles()
    {
        await _pair.Server.WaitPost(() =>
        {
            for (var i = 0; i < CyclesPerCall; i++)
            {
                _atmosphereSystem.RunProcessingFull(_station, _mapAtmosphere, _atmosphereSystem.AtmosTime);
            }
        });
    }
}
