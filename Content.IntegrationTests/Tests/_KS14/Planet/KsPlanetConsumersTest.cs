#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Planet;
using Content.Server.Gateway.Components;
using Content.Server.Parallax;
using Content.Server.Procedural;
using Content.Server.Salvage;
using Content.Server.Salvage.Expeditions;
using Content.Server.Shuttles.Components;
using Content.Shared._KS14.Planet;
using Content.Shared.CCVar;
using Content.Shared.Construction.EntitySystems;
using Content.Shared.Light.Components;
using Content.Shared.Procedural;
using Content.Shared.Salvage;
using Content.Shared.Salvage.Expeditions;
using Content.Shared.Salvage.Expeditions.Modifiers;
using Robust.Shared.Console;
using Robust.Shared.Log;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.CPUJob.JobQueues.Queues;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Planet;

/// <summary>
///     Everything that makes a planet makes a generated one, kept clear where it builds: salvage expeditions around their
///         dungeon and landing pad, gateway destinations around their gateway and dungeon, the arrivals terminal around
///         its grid, and the <c>planet</c> command.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPlanetSystem))]
public sealed class KsPlanetConsumersTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksPlanet
  id: KsTestConsumerPlanet
  size: 128,128
  baseTile: FloorSnow
";

    private static readonly ProtoId<SalvageDifficultyPrototype> Moderate = "Moderate";

    /// <summary>
    ///     Tiles in a box whose planet layout has something standing on them: rock, a tree, a river.
    /// </summary>
    private static List<Vector2i> Blocked(KsPlanetSystem planets, EntityUid map, IEnumerable<Vector2i> tiles)
    {
        var list = tiles.ToList();
        var bottomLeft = list.Aggregate(new Vector2i(int.MaxValue, int.MaxValue), Vector2i.ComponentMin);
        var topRight = list.Aggregate(new Vector2i(int.MinValue, int.MinValue), Vector2i.ComponentMax);
        planets.EnsureRegionsIn(map, new Box2i(bottomLeft, topRight + Vector2i.One));

        var terrain = planets.GetTerrain(map)!;
        return list.Where(tile => !terrain.TryGet(terrain.WrapTile(tile), out _, out var entity) || entity != 0).ToList();
    }

    private static IEnumerable<Vector2i> Box(Vector2i centre, int halfSize)
    {
        for (var y = -halfSize; y <= halfSize; y++)
        {
            for (var x = -halfSize; x <= halfSize; x++)
            {
                yield return centre + new Vector2i(x, y);
            }
        }
    }

    /// <summary>
    ///     Each expedition biome lands on its planet, with nothing of the planet's standing in the dungeon or on the
    ///         landing pad, and the planet left to the salvage system to pause.
    /// </summary>
    [Test]
    public async Task ExpeditionLandsOnItsPlanet()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var planets = server.System<KsPlanetSystem>();
        var salvage = server.System<SharedSalvageSystem>();
        var difficulty = server.ProtoMan.Index(Moderate);

        // A seed for each biome that has a planet.
        var seeds = new Dictionary<string, int>();
        var biomes = server.ProtoMan.EnumeratePrototypes<SalvageBiomeModPrototype>()
            .Where(b => b.KsPlanet != null)
            .ToDictionary(b => b.ID);

        for (var seed = 0; seed < 10000 && seeds.Count < biomes.Count; seed++)
        {
            var biome = salvage.GetMission(difficulty, seed).Biome;

            if (biomes.ContainsKey(biome))
                seeds.TryAdd(biome, seed);
        }

        Assert.That(seeds.Keys, Is.EquivalentTo(biomes.Keys), "a mission found for every biome");

        foreach (var (biomeId, seed) in seeds)
        {
            var missionParams = new SalvageMissionParams { Seed = seed, Difficulty = Moderate };
            var queue = new JobQueue(100);
            SpawnSalvageMissionJob job = default!;

            await server.WaitPost(() =>
            {
                var station = entMan.SpawnEntity(null, MapCoordinates.Nullspace);
                job = new SpawnSalvageMissionJob(
                    100,
                    entMan,
                    server.ResolveDependency<IGameTiming>(),
                    server.ResolveDependency<ILogManager>(),
                    server.ProtoMan,
                    server.System<AnchorableSystem>(),
                    server.System<BiomeSystem>(),
                    server.System<DungeonSystem>(),
                    server.System<MetaDataSystem>(),
                    server.System<SharedMapSystem>(),
                    station,
                    null,
                    missionParams);
                queue.EnqueueJob(job);
            });

            for (var i = 0; i < 600 && job.Status != JobStatus.Finished; i++)
            {
                await server.WaitPost(() => queue.Process());
                await server.WaitRunTicks(1);
            }

            Assert.That(job.Status, Is.EqualTo(JobStatus.Finished), $"{biomeId}: the mission spawned");
            Assert.That(job.Result, $"{biomeId}: and has a dungeon");

            await server.WaitAssertion(() =>
            {
                var mapUid = entMan.AllEntities<SalvageExpeditionComponent>()
                    .Single(e => e.Comp.MissionParams == missionParams).Owner;
                var mission = salvage.GetMission(difficulty, seed);

                Assert.That(entMan.GetComponent<KsPlanetComponent>(mapUid).Prototype, Is.EqualTo(biomes[biomeId].KsPlanet),
                    $"{biomeId} lands on its planet");

                // Nothing is streamed in yet, so every tile on the map is the dungeon's.
                var map = server.System<SharedMapSystem>();
                var dungeonTiles = map.GetAllTiles(mapUid, entMan.GetComponent<MapGridComponent>(mapUid))
                    .Select(t => t.GridIndices)
                    .ToList();
                Assert.That(dungeonTiles, Is.Not.Empty);
                Assert.That(Blocked(planets, mapUid, dungeonTiles), Is.Empty, $"{biomeId}: nothing of the planet's in the dungeon");
                Assert.That(Blocked(planets, mapUid, Box(Vector2i.Zero, 20)), Is.Empty, $"{biomeId}: nor on the landing pad");

                Assert.That(map.IsPaused(mapUid), "paused by the salvage system until the shuttle comes");

                if (mission.Color is { } color)
                {
                    Assert.That(entMan.HasComponent<LightCycleComponent>(mapUid), Is.False, $"{biomeId}: no day cycle over the mission's light");
                    Assert.That(entMan.GetComponent<MapLightComponent>(mapUid).AmbientLightColor, Is.EqualTo(color));
                }

                entMan.DeleteEntity(mapUid);
            });
        }
    }

    /// <summary>
    ///     A gateway destination is a generated planet, open around its gateway and where its dungeon will go.
    /// </summary>
    [Test]
    public async Task GatewayDestinationIsAPlanet()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var planets = server.System<KsPlanetSystem>();
        await OverrideCVar(Side.Server, CCVars.GatewayGeneratorEnabled, true);
        var testMap = await Pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            var generator = entMan.SpawnEntity(null, testMap.MapCoords);
            entMan.AddComponent<GatewayGeneratorComponent>(generator);
            entMan.RunMapInit(generator, entMan.GetComponent<MetaDataComponent>(generator));
        });

        await server.WaitAssertion(() =>
        {
            var destinations = entMan.AllEntities<GatewayGeneratorDestinationComponent>().ToList();
            Assert.That(destinations, Is.Not.Empty, "destinations were made");

            foreach (var destination in destinations)
            {
                Assert.That(entMan.GetComponent<KsPlanetComponent>(destination).Prototype.Id, Is.EqualTo("GatewayPlainsPlanet"));

                // The dungeon goes a few tiles from the gateway, in any direction.
                Assert.That(Blocked(planets, destination, Box(destination.Comp.Origin, 40)), Is.Empty,
                    "open around the gateway and its dungeon");
            }
        });
    }

    /// <summary>
    ///     The arrivals terminal goes on a generated planet, its grid kept clear.
    /// </summary>
    [Test]
    public async Task ArrivalsTerminalIsOnAPlanet()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var planets = server.System<KsPlanetSystem>();
        await OverrideCVar(Side.Server, CCVars.ArrivalsPlanet, true);
        // The terminal only exists in the older, terminal-based arrivals.
        await OverrideCVar(Side.Server, Content.Shared._KS14.CCVar.KsCCVars.ArrivalsOnDemand, false);

        // Turning arrivals on builds the terminal there and then, so on the game thread.
        await server.WaitPost(() => server.CfgMan.SetCVar(CCVars.ArrivalsShuttles, true));

        await server.WaitAssertion(() =>
        {
            var terminal = entMan.AllEntities<ArrivalsSourceComponent>().Single().Owner;
            var mapUid = entMan.GetComponent<TransformComponent>(terminal).MapUid!.Value;
            Assert.That(entMan.HasComponent<KsPlanetComponent>(mapUid), "the terminal's map is a planet");

            var map = server.System<SharedMapSystem>();
            var tiles = map.GetAllTiles(terminal, entMan.GetComponent<MapGridComponent>(terminal))
                .Select(t => map.TileIndicesFor(mapUid, entMan.GetComponent<MapGridComponent>(mapUid),
                    map.GridTileToWorld(terminal, entMan.GetComponent<MapGridComponent>(terminal), t.GridIndices)))
                .ToList();
            Assert.That(Blocked(planets, mapUid, tiles), Is.Empty, "nothing of the planet's under the terminal");
        });

        await server.WaitPost(() => server.CfgMan.SetCVar(CCVars.ArrivalsShuttles, false));
    }

    [Test]
    public async Task PlanetCommandMakesAPlanet()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var console = server.ResolveDependency<IConsoleHost>();

        await server.WaitPost(() => console.ExecuteCommand($"planet {testMap.MapId} KsTestConsumerPlanet"));
        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.GetComponent<KsPlanetComponent>(testMap.MapUid).Prototype.Id, Is.EqualTo("KsTestConsumerPlanet"));
        });
    }

    /// <summary>
    ///     Every region under a box is there once asked for, wherever the box lies against the regions' lines and past
    ///         the planet's edge too.
    /// </summary>
    [TestCase(-130, 130)]
    [TestCase(-1100, -900)]
    public async Task RegionsAreEnsuredUnderAWholeBox(int from, int to)
    {
        var server = Pair.Server;
        var planets = server.System<KsPlanetSystem>();

        await server.WaitAssertion(() =>
        {
            var planet = planets.CreatePlanet("KsTestPlanetLarge", seed: 7);
            planets.EnsureRegionsIn(planet, new Box2i(from, from, to, to));
            var terrain = planets.GetTerrain(planet)!;
            var missing = new List<Vector2i>();

            for (var y = from; y < to; y++)
            {
                for (var x = from; x < to; x++)
                {
                    if (!terrain.TryGet(terrain.WrapTile(new Vector2i(x, y)), out _, out _))
                        missing.Add(new Vector2i(x, y));
                }
            }

            Assert.That(missing, Is.Empty, "the terrain answers for every tile of the box");
        });
    }
}
