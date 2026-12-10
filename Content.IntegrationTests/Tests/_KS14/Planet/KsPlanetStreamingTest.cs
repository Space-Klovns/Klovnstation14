#nullable enable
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
  size: 1024,1024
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
            Assert.That(planets.GetLayout(planet), Is.Not.Null);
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
    ///     Thirty full-size planets with nobody on them get laid out and then cost nothing: no tiles, no entities.
    /// </summary>
    [Test]
    public async Task ManyIdlePlanetsCostNothing()
    {
        var server = Pair.Server;
        var planets = server.System<KsPlanetSystem>();
        var made = new EntityUid[30];
        await server.WaitPost(() =>
        {
            for (var i = 0; i < made.Length; i++)
            {
                made[i] = planets.CreatePlanet("KsTestPlanetLarge", seed: i);
            }
        });

        // They lay themselves out a few at a time, in the background, while the server runs.
        var ready = false;

        for (var i = 0; i < 6000 && !ready; i++)
        {
            await Pair.RunTicksSync(5);
            await server.WaitPost(() => ready = made.All(p => planets.IsReady(p)));
        }

        await server.WaitAssertion(() =>
        {
            var map = server.System<SharedMapSystem>();

            foreach (var planet in made)
            {
                Assert.That(planets.IsReady(planet), $"{planet} laid out");
                var grid = server.EntMan.GetComponent<MapGridComponent>(planet);
                Assert.That(map.GetAllTiles(planet, grid).Any(), Is.False, "an idle planet has no tiles in");
                Assert.That(map.IsPaused(planet), "and sits paused");
            }
        });

        // What a planet keeps after laying out: two bytes a tile, and next to nothing else for a planet without mobs.
        await server.WaitAssertion(() =>
        {
            foreach (var planet in made)
            {
                var layout = planets.GetLayout(planet)!;
                Assert.That(layout.Tiles.Length + layout.Entities.Length, Is.EqualTo(2 * layout.Width * layout.Height));
            }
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
}
