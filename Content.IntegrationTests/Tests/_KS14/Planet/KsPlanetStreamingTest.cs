#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Planet;
using Content.Shared._KS14.CCVar;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Planet;

/// <summary>
///     A planet streaming in around a viewer, going again when they leave, and leaving alone what anyone changed.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPlanetSystem))]
public sealed class KsPlanetStreamingTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
# Anchored by default, like real rock, so an untouched one is still its prototype.
- type: entity
  id: KsTestPlanetBoulder
  components:
  - type: Transform
    anchored: true

# Rock on every tile, so that what is missing is easy to see.
- type: ksPlanet
  id: KsTestPlanetSolid
  size: 128,128
  baseTile: FloorSnow
  stationClearance: 0
  ensureConnectivity: false
  entities:
  - barrier: true
    entities:
    - KsTestPlanetBoulder
    threshold: -2
    noise:
      seed: 0
      noiseType: OpenSimplex2
      frequency: 0.01

- type: ksPlanet
  id: KsTestPlanetLarge
  size: 2048,2048
  baseTile: FloorSnow
  entities:
  - barrier: true
    entities:
    - KsTestPlanetBoulder
    threshold: 0.3
    noise:
      seed: 0
      noiseType: OpenSimplex2
      frequency: 0.02
";

    private const string Boulder = "KsTestPlanetBoulder";

    private async Task<EntityUid> MakePlanetAsync(string proto)
    {
        var server = Pair.Server;
        var planets = server.System<KsPlanetSystem>();
        EntityUid planet = default;

        await server.WaitPost(() =>
        {
            planet = planets.CreatePlanet(proto, seed: 7);
            Assert.That(planets.GetTerrain(planet), Is.Not.Null);
        });

        return planet;
    }

    private async Task<EntityUid> PutViewerAsync(MapCoordinates coordinates)
    {
        var server = Pair.Server;
        EntityUid viewer = default;

        await server.WaitPost(() =>
        {
            viewer = server.EntMan.SpawnEntity(null, coordinates);
            server.EntMan.EnsureComponent<EyeComponent>(viewer);
            server.PlayerMan.SetAttachedEntity(Pair.Player!, viewer);
        });

        return viewer;
    }

    private async Task RunSecondsAsync(float seconds)
    {
        var tickRate = Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        await Pair.RunTicksSync((int) MathF.Ceiling(seconds * tickRate));
    }

    private bool HasTile(EntityUid planet, Vector2i indices)
    {
        var map = Pair.Server.System<SharedMapSystem>();
        var grid = Pair.Server.EntMan.GetComponent<MapGridComponent>(planet);
        return map.TryGetTileRef(planet, grid, indices, out var tile) && !tile.Tile.IsEmpty;
    }

    private bool HasBoulder(EntityUid planet, Vector2i indices)
    {
        var map = Pair.Server.System<SharedMapSystem>();
        var grid = Pair.Server.EntMan.GetComponent<MapGridComponent>(planet);
        var anchored = map.GetAnchoredEntitiesEnumerator(planet, grid, indices);

        while (anchored.MoveNext(out var uid))
        {
            if (Pair.Server.EntMan.GetComponent<MetaDataComponent>(uid.Value).EntityPrototype?.ID == Boulder)
                return true;
        }

        return false;
    }

    private MapCoordinates At(EntityUid planet, Vector2 position)
    {
        return new MapCoordinates(position, Pair.Server.EntMan.GetComponent<TransformComponent>(planet).MapID);
    }

    [Test]
    public async Task StreamsInAroundAViewerAndOutAfterTheyLeave()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetUnloadDelay, 0.5f);
        var planet = await MakePlanetAsync("KsTestPlanetSolid");

        await server.WaitAssertion(() => Assert.That(HasTile(planet, Vector2i.Zero), Is.False, "nothing loads with nobody there"));

        var viewer = await PutViewerAsync(At(planet, new Vector2(0.5f, 0.5f)));
        await RunSecondsAsync(1f);

        await server.WaitAssertion(() =>
        {
            Assert.That(HasTile(planet, Vector2i.Zero), "the viewer's tile is in");
            Assert.That(HasBoulder(planet, new Vector2i(3, 3)), "the layout's rock is in");
            Assert.That(HasTile(planet, new Vector2i(60, 0)), Is.False, "far tiles stay out");
        });

        // Away to another map: everything goes after the delay.
        var elsewhere = await Pair.CreateTestMap();
        await server.WaitPost(() => server.EntMan.System<SharedTransformSystem>().SetMapCoordinates(viewer, new MapCoordinates(Vector2.Zero, elsewhere.MapId)));
        await RunSecondsAsync(2f);

        await server.WaitAssertion(() =>
        {
            Assert.That(HasTile(planet, Vector2i.Zero), Is.False, "the planet streamed out");
            Assert.That(HasBoulder(planet, new Vector2i(3, 3)), Is.False, "and its rock with it");
        });
    }

    [Test]
    public async Task MinedRockStaysMined()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetUnloadDelay, 0.5f);
        var planet = await MakePlanetAsync("KsTestPlanetSolid");
        var viewer = await PutViewerAsync(At(planet, new Vector2(0.5f, 0.5f)));
        await RunSecondsAsync(1f);

        var mined = new Vector2i(2, 2);
        var map = server.System<SharedMapSystem>();

        await server.WaitPost(() =>
        {
            var grid = server.EntMan.GetComponent<MapGridComponent>(planet);
            var anchored = map.GetAnchoredEntitiesEnumerator(planet, grid, mined);
            Assert.That(anchored.MoveNext(out var rock));
            server.EntMan.DeleteEntity(rock!.Value);
        });

        var elsewhere = await Pair.CreateTestMap();
        var transform = server.EntMan.System<SharedTransformSystem>();
        await server.WaitPost(() => transform.SetMapCoordinates(viewer, new MapCoordinates(Vector2.Zero, elsewhere.MapId)));
        await RunSecondsAsync(2f);
        await server.WaitAssertion(() => Assert.That(HasTile(planet, new Vector2i(3, 3)), Is.False, "the chunk streamed out meanwhile"));
        await server.WaitPost(() => transform.SetMapCoordinates(viewer, At(planet, new Vector2(0.5f, 0.5f))));
        await RunSecondsAsync(1f);

        await server.WaitAssertion(() =>
        {
            Assert.That(HasBoulder(planet, new Vector2i(3, 3)), "the chunk came back");
            Assert.That(HasBoulder(planet, mined), Is.False, "the mined rock didn't");
        });
    }

    /// <summary>
    ///     A grid that lands on the planet after it was laid out gets no rock spawned inside it.
    /// </summary>
    [Test]
    public async Task NothingSpawnsUnderALandedGrid()
    {
        var server = Pair.Server;
        var planet = await MakePlanetAsync("KsTestPlanetSolid");
        var map = server.System<SharedMapSystem>();
        var mapId = server.EntMan.GetComponent<TransformComponent>(planet).MapID;

        await server.WaitPost(() =>
        {
            var landed = map.CreateGridEntity(mapId);
            server.EntMan.System<SharedTransformSystem>().SetWorldPosition(landed.Owner, new Vector2(4f, 4f));

            for (var x = 0; x < 8; x++)
            {
                for (var y = 0; y < 8; y++)
                {
                    map.SetTile(landed, new Vector2i(x, y), new Tile(1));
                }
            }
        });

        await PutViewerAsync(At(planet, new Vector2(0.5f, 0.5f)));
        await RunSecondsAsync(1f);

        await server.WaitAssertion(() =>
        {
            Assert.That(HasBoulder(planet, new Vector2i(2, 2)), "rock beside the grid");
            Assert.That(HasBoulder(planet, new Vector2i(6, 6)), Is.False, "none under it");
        });
    }

    /// <summary>
    ///     Three hundred full-size planets with nobody on them: made at once, with no terrain built, paused, and costing
    ///         next to no memory.
    /// </summary>
    [Test]
    public async Task ManyIdlePlanetsCostNothing()
    {
        var server = Pair.Server;
        var planets = server.System<KsPlanetSystem>();
        var made = new EntityUid[300];
        long before = 0;
        long afterMaking = 0;
        long afterFirstVisit = 0;
        long afterIdling = 0;

        await server.WaitPost(() =>
        {
            before = GC.GetAllocatedBytesForCurrentThread();

            for (var i = 0; i < made.Length; i++)
            {
                made[i] = planets.CreatePlanet("KsTestPlanetLarge", seed: i);
            }

            afterMaking = GC.GetAllocatedBytesForCurrentThread();
        });

        const int idleTicks = 30;
        await Pair.RunTicksSync(idleTicks);
        await server.WaitPost(() => afterFirstVisit = GC.GetAllocatedBytesForCurrentThread());
        await Pair.RunTicksSync(idleTicks);

        await server.WaitAssertion(() =>
        {
            afterIdling = GC.GetAllocatedBytesForCurrentThread();
            var map = server.System<SharedMapSystem>();

            foreach (var planet in made)
            {
                Assert.That(planets.IsReady(planet), $"{planet} is a planet at once");
                Assert.That(planets.GetTerrain(planet)!.Regions, Is.Empty, "no terrain is built for nobody");
                var grid = server.EntMan.GetComponent<MapGridComponent>(planet);
                Assert.That(map.GetAllTiles(planet, grid).Any(), Is.False, "an idle planet has no tiles in");
                Assert.That(map.IsPaused(planet), "and sits paused");
            }
        });

        // What the server's thread allocated, which other tests running and the garbage collector don't move.
        var makingEach = (afterMaking - before) / 1024f / made.Length;
        var firstVisitEach = (afterFirstVisit - afterMaking) / 1024f / made.Length;
        var idlingEach = (afterIdling - afterFirstVisit) / 1024f / made.Length;
        TestContext.Out.WriteLine($"an idle 2048x2048 planet allocates {makingEach:F1} KB when made, {firstVisitEach:F1} KB when first visited and {idlingEach:F1} KB over {idleTicks} ticks after that");
        Assert.Multiple(() =>
        {
            // Building one region of terrain takes several times this.
            Assert.That(makingEach, Is.LessThan(100f), "making a planet does no terrain work");
            // All in the one tick that first visits the new planets.
            Assert.That(firstVisitEach, Is.LessThan(400f), "a new planet nobody is on costs little memory");
            Assert.That(idlingEach, Is.LessThan(10f), "a planet that goes on idling costs next to nothing");
        });
    }

    /// <summary>
    ///     Regions nobody is near are dropped, and come back exactly as they were.
    /// </summary>
    [Test]
    public async Task DroppedRegionsComeBackTheSame()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetUnloadDelay, 0.5f);
        await OverrideCVar(Side.Server, KsCCVars.PlanetRegionTtl, 0.5f);
        var planets = server.System<KsPlanetSystem>();
        var planet = await MakePlanetAsync("KsTestPlanetLarge");
        var viewer = await PutViewerAsync(At(planet, new Vector2(0.5f, 0.5f)));
        await RunSecondsAsync(1.5f);

        var area = new List<Vector2i>();

        for (var y = -16; y <= 16; y++)
        {
            for (var x = -16; x <= 16; x++)
            {
                area.Add(new Vector2i(x, y));
            }
        }

        HashSet<Vector2i> Boulders() => area.Where(t => HasBoulder(planet, t)).ToHashSet();

        HashSet<Vector2i> first = default!;
        await server.WaitPost(() => first = Boulders());
        Assert.That(first, Is.Not.Empty, "the test planet has rock here");

        var elsewhere = await Pair.CreateTestMap();
        var transform = server.EntMan.System<SharedTransformSystem>();
        await server.WaitPost(() => transform.SetMapCoordinates(viewer, new MapCoordinates(Vector2.Zero, elsewhere.MapId)));
        await RunSecondsAsync(3f);
        await server.WaitAssertion(() => Assert.That(planets.GetTerrain(planet)!.Regions, Is.Empty, "the regions were dropped"));

        await server.WaitPost(() => transform.SetMapCoordinates(viewer, At(planet, new Vector2(0.5f, 0.5f))));
        await RunSecondsAsync(1.5f);
        await server.WaitAssertion(() => Assert.That(Boulders(), Is.EquivalentTo(first), "rebuilt exactly"));
    }

    /// <summary>
    ///     Starting a round on a big planet builds only the regions under the start area, not the planet.
    /// </summary>
    [Test]
    public async Task RoundStartBuildsOnlyTheStartArea()
    {
        var server = Pair.Server;
        var planets = server.System<KsPlanetSystem>();
        var map = server.System<SharedMapSystem>();

        await server.WaitAssertion(() =>
        {
            var mapUid = map.CreateMap(out var mapId, runMapInit: false);
            var station = map.CreateGridEntity(mapId);
            map.SetTile(station, Vector2i.Zero, new Tile(1));
            planets.MakePlanet(mapUid, "KsTestPlanetLarge", seed: 4);

            map.InitializeMap(mapId);

            var terrain = planets.GetTerrain(mapUid)!;
            Assert.That(terrain.Regions.Count, Is.InRange(1, 9), "only the regions under the start area");
            Assert.That(HasTile(mapUid, new Vector2i(40, 0)), "and the start area is in");
        });
    }

    [Test]
    public async Task AdminCommandMakesAndListsPlanets()
    {
        var server = Pair.Server;
        var consoleHost = server.ResolveDependency<Robust.Shared.Console.IConsoleHost>();
        var planets = server.System<KsPlanetSystem>();
        var before = 0;

        await server.WaitPost(() =>
        {
            before = planets.GetStatuses().Count;
            consoleHost.ExecuteCommand("ksplanet create KsTestPlanetSolid 12");
        });

        await server.WaitAssertion(() =>
        {
            var made = planets.GetStatuses().Skip(before).ToList();
            Assert.That(made, Has.Count.EqualTo(1), "the command made a planet");
            Assert.That(made[0].Prototype.Id, Is.EqualTo("KsTestPlanetSolid"));
            Assert.That(made[0].Size, Is.EqualTo(new Vector2i(128, 128)));
            Assert.DoesNotThrow(() => consoleHost.ExecuteCommand("ksplanet info"));
        });
    }

    /// <summary>
    ///     A loader that never stops reaching new ground still has the ground behind it streamed out: loading must not
    ///         take all the time unloading needs.
    /// </summary>
    [Test]
    public async Task UnloadingKeepsUpWithAMovingLoader()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetUnloadDelay, 0.5f);
        // Next to no time to spend: only the guaranteed minimum gets done each tick.
        await OverrideCVar(Side.Server, KsCCVars.PlanetStreamBudget, 0.01f);
        var planets = server.System<KsPlanetSystem>();
        var planet = await MakePlanetAsync("KsTestPlanetLarge");
        var viewer = await PutViewerAsync(At(planet, new Vector2(0.5f, 0.5f)));
        var transform = server.System<SharedTransformSystem>();
        var tickRate = server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        var peak = 0;

        // Thirty seconds at a run, always onto fresh ground.
        for (var second = 0; second < 30; second++)
        {
            for (var tick = 0; tick < tickRate; tick++)
            {
                await server.WaitPost(() => transform.SetWorldPosition(viewer, transform.GetWorldPosition(viewer) + new Vector2(7f / tickRate, 0f)));
                await Pair.RunTicksSync(1);
            }

            await server.WaitPost(() => peak = Math.Max(peak, planets.GetStatuses().Single(s => s.Map == planet).LoadedChunks));
        }

        // What a loader keeps around it, with room for the delay before a chunk goes.
        Assert.That(peak, Is.LessThan(80), "chunks behind the loader were streamed out as it went");
        Assert.That(planets.Stats.ChunksUnloaded, Is.GreaterThan(0));
    }

    /// <summary>
    ///     A chunk filled a slice at a time still ends up with everything the layout puts on it.
    /// </summary>
    [Test]
    public async Task SlicedChunksFillCompletely()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetStreamBudget, 0.01f);
        var planet = await MakePlanetAsync("KsTestPlanetSolid");
        await PutViewerAsync(At(planet, new Vector2(0.5f, 0.5f)));
        await RunSecondsAsync(5f);

        await server.WaitAssertion(() =>
        {
            for (var y = 0; y < 16; y++)
            {
                for (var x = 0; x < 16; x++)
                {
                    Assert.That(HasBoulder(planet, new Vector2i(x, y)), $"rock at {x},{y}");
                }
            }
        });
    }

    /// <summary>
    ///     Chunks that were in but not yet filled when the round starts are filled there and then.
    /// </summary>
    [Test]
    public async Task RoundStartFinishesHalfFilledChunks()
    {
        var server = Pair.Server;
        // Next to no time to spend, so that chunks come in faster than they are filled.
        await OverrideCVar(Side.Server, KsCCVars.PlanetStreamBudget, 0f);
        var mapSystem = server.System<SharedMapSystem>();
        EntityUid planet = default;
        var mapId = MapId.Nullspace;

        await server.WaitPost(() =>
        {
            planet = mapSystem.CreateMap(out mapId, runMapInit: false);
            // Tile 0, 0 is the station's, which is kept clear.
            server.System<KsPlanetSystem>().MakePlanet(planet, "KsTestPlanetSolid", seed: 4, footprints: [new Box2i(0, 0, 1, 1)]);
        });

        var unfilled = new List<Vector2i>();

        for (var tick = 0; tick < 600 && unfilled.Count == 0; tick++)
        {
            await Pair.RunTicksSync(1);
            await server.WaitPost(() =>
            {
                unfilled.AddRange(from x in Enumerable.Range(-64, 128)
                    from y in Enumerable.Range(-64, 128)
                    let tile = new Vector2i(x, y)
                    where tile != Vector2i.Zero && HasTile(planet, tile) && !HasBoulder(planet, tile)
                    select tile);

                if (unfilled.Count == 0)
                    return;

                mapSystem.InitializeMap(mapId);
                Assert.That(unfilled.Where(tile => !HasBoulder(planet, tile)), Is.Empty, "the round starts with every chunk filled");
            });
        }

        Assert.That(unfilled, Is.Not.Empty, "the control: some chunk was in but not filled before the round");
    }
}
