#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Planet;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules.Components;
using Content.Shared._KS14.CCVar;
using Content.Shared.Antag;
using Content.Shared.Inventory;
using Content.Shared.Maps;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Planet;

/// <summary>
///     The lone operative on a planet: no shuttle, put down on foot near the station, with what the shuttle held.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPlanetRuleOverrideSystem))]
public sealed class KsPlanetLoneOpTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksPlanet
  id: KsTestLoneOpPlanet
  size: 256,256
  baseTile: FloorSnow
  # Thick rock, so that most spots near the station are walled off from it.
  entities:
  - barrier: true
    entities:
    - KsTestLoneOpRock
    threshold: -0.45
    noise:
      seed: 0
      noiseType: Cellular
      frequency: 0.08
      fractalType: FBm
      octaves: 3
      cellularDistanceFunction: Euclidean
      cellularReturnType: Distance2

- type: entity
  id: KsTestLoneOpRock
  components:
  - type: Transform
    anchored: true
";

    private const string Rule = "LoneOpsSpawn";
    private static readonly ProtoId<AntagSpecifierPrototype> LoneOp = "LoneOp";
    private static readonly ProtoId<GameMapPrototype> DevMap = "Dev";

    /// <summary>
    ///     Loads the Dev station, on a planet if asked, and adds the lone op rule. Returns the rule and the station's
    ///         largest grid.
    /// </summary>
    private async Task<(EntityUid Rule, EntityUid StationGrid, int MapsBefore)> StartAsync(bool planet)
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetForce, planet ? "KsTestLoneOpPlanet" : string.Empty);
        await OverrideCVar(Side.Server, KsCCVars.PlanetSeed, 12345);

        EntityUid rule = default, stationGrid = default;
        var mapsBefore = 0;

        await server.WaitPost(() =>
        {
            var map = server.System<SharedMapSystem>();
            server.System<GameTicker>().LoadGameMap(server.ProtoMan.Index(DevMap), out var mapId);
            map.InitializeMap(mapId);

            stationGrid = map.GetAllGrids(mapId)
                .Where(g => g.Owner != map.GetMap(mapId))
                .MaxBy(g => g.Comp.LocalAABB.Size.LengthSquared())
                .Owner;

            mapsBefore = server.EntMan.Count<MapComponent>();
            rule = server.System<GameTicker>().AddGameRule(Rule);
        });

        return (rule, stationGrid, mapsBefore);
    }

    [Test]
    public async Task OnAPlanetTheLoneOpWalksIn()
    {
        var server = Pair.Server;
        var (rule, stationGrid, mapsBefore) = await StartAsync(planet: true);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.HasComponent<LoadMapRuleComponent>(rule), Is.False, "no shuttle to load");
            Assert.That(server.EntMan.Count<MapComponent>(), Is.EqualTo(mapsBefore), "and no map made for one");

            var overrideComp = server.EntMan.GetComponent<KsPlanetRuleOverrideComponent>(rule);
            Assert.That(overrideComp.Spot, Is.Not.Null, "a spot was found");

            var transform = server.System<SharedTransformSystem>();
            var spot = overrideComp.Spot!.Value;
            Assert.That(spot.MapId, Is.EqualTo(server.EntMan.GetComponent<TransformComponent>(stationGrid).MapID), "on the station's planet");


            var bounds = transform.GetWorldMatrix(stationGrid)
                .TransformBox(server.EntMan.GetComponent<MapGridComponent>(stationGrid).LocalAABB);
            var dx = MathF.Max(MathF.Max(bounds.Left - spot.Position.X, spot.Position.X - bounds.Right), 0f);
            var dy = MathF.Max(MathF.Max(bounds.Bottom - spot.Position.Y, spot.Position.Y - bounds.Top), 0f);
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            Assert.That(distance, Is.InRange(overrideComp.MinDistance, overrideComp.MaxDistance), "a short walk from the station");

            // And that walk needs nothing broken: open ground all the way, near the station, as the planet lays it out.
            var terrain = server.System<KsPlanetSystem>().GetTerrain(transform.GetMap(stationGrid)!.Value)!;
            var goal = bounds.Enlarged(1f);
            var nearby = bounds.Enlarged(overrideComp.MaxDistance + 2f);

            bool Walkable(Vector2i start)
            {
                var seen = new HashSet<Vector2i> { start };
                var frontier = new Queue<Vector2i>();
                frontier.Enqueue(start);

                while (frontier.TryDequeue(out var tile))
                {
                    if (goal.Contains((System.Numerics.Vector2) tile + new System.Numerics.Vector2(0.5f)))
                        return true;

                    foreach (var step in new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) })
                    {
                        var next = tile + step;

                        if (nearby.Contains((System.Numerics.Vector2) next + new System.Numerics.Vector2(0.5f)) &&
                            seen.Add(next) && terrain.TryGet(next, out _, out var entity) && entity == 0)
                        {
                            frontier.Enqueue(next);
                        }
                    }
                }

                return false;
            }

            // The control: open ground in the ring that is walled off from the station does exist here, so a spot
            // picked without checking could land in it.
            var walledOff = 0;

            for (var y = (int) MathF.Floor(nearby.Bottom); y < nearby.Top; y++)
            {
                for (var x = (int) MathF.Floor(nearby.Left); x < nearby.Right; x++)
                {
                    var tile = new Vector2i(x, y);
                    var centre = (System.Numerics.Vector2) tile + new System.Numerics.Vector2(0.5f);
                    var tdx = MathF.Max(MathF.Max(bounds.Left - centre.X, centre.X - bounds.Right), 0f);
                    var tdy = MathF.Max(MathF.Max(bounds.Bottom - centre.Y, centre.Y - bounds.Top), 0f);
                    var ring = MathF.Sqrt(tdx * tdx + tdy * tdy);

                    if (ring >= overrideComp.MinDistance && ring <= overrideComp.MaxDistance &&
                        terrain.TryGet(tile, out _, out var entity) && entity == 0 && !Walkable(tile))
                    {
                        walledOff++;
                    }
                }
            }

            TestContext.Out.WriteLine($"walled-off open tiles in the ring: {walledOff}");
            Assert.That(walledOff, Is.GreaterThan(0), "the test planet has walled-off ground near the station");

            var start = new Vector2i((int) MathF.Floor(spot.Position.X), (int) MathF.Floor(spot.Position.Y));
            var reached = Walkable(start);

            // Many more spots, so a missing check would be caught whatever this one happened to be.
            var planets = server.System<KsPlanetSystem>();
            var planetUid = transform.GetMap(stationGrid)!.Value;

            for (var seed = 0; seed < 400; seed++)
            {
                Assert.That(planets.TryFindOpenTile(planetUid, bounds, overrideComp.MinDistance, overrideComp.MaxDistance,
                    new System.Random(seed), out var other), $"a spot for seed {seed}");
                Assert.That(Walkable(other), $"the spot for seed {seed}, {other}, can be walked from");
            }
            Assert.That(reached, "the station can be walked to from the spot");

            // Where the antag selection system asks, it is told that spot.
            var ev = new AntagSelectLocationEvent(
                (rule, server.EntMan.GetComponent<AntagSelectionComponent>(rule)),
                server.ProtoMan.Index(LoneOp));
            server.EntMan.EventBus.RaiseLocalEvent(rule, ref ev, true);
            Assert.That(ev.Coordinates, Is.EqualTo(new[] { spot }));
        });
    }

    [Test]
    public async Task TheLoneOpGetsTheShuttlesSupplies()
    {
        var server = Pair.Server;
        var (rule, _, _) = await StartAsync(planet: true);

        await server.WaitAssertion(() =>
        {
            var overrideComp = server.EntMan.GetComponent<KsPlanetRuleOverrideComponent>(rule);

            // The station's nuke, and one elsewhere whose code the paper mustn't give instead.
            var station = overrideComp.Station!.Value;
            var largest = server.System<Content.Server.Station.Systems.StationSystem>().GetLargestGrid(station)!.Value;
            var mapSystem = server.System<SharedMapSystem>();
            var largestGrid = server.EntMan.GetComponent<MapGridComponent>(largest);
            var floor = mapSystem.GetAllTiles(largest, largestGrid).First().GridIndices;
            var stationNuke = server.EntMan.SpawnEntity("NuclearBomb", mapSystem.GridTileToLocal(largest, largestGrid, floor));
            Assert.That(server.EntMan.GetComponent<Content.Server.Nuke.NukeComponent>(stationNuke).OriginStation, Is.EqualTo(station),
                "the station's nuke knows its station, as in a round");
            // Out on the planet, where a code paper left to itself finds it.
            var spot = overrideComp.Spot!.Value;
            var decoyNuke = server.EntMan.SpawnEntity("NuclearBomb", spot.Offset(new System.Numerics.Vector2(3f, 0f)));

            var mob = server.EntMan.SpawnEntity("MobHuman", spot);
            var bag = server.EntMan.SpawnEntity("ClothingBackpack", spot);
            Assert.That(server.System<InventorySystem>().TryEquip(mob, bag, "back", silent: true, force: true));

            var ev = new AfterAntagEntitySelectedEvent(
                null,
                mob,
                (rule, server.EntMan.GetComponent<AntagSelectionComponent>(rule)),
                server.ProtoMan.Index(LoneOp));
            server.EntMan.EventBus.RaiseLocalEvent(rule, ref ev, true);

            var containers = server.System<SharedContainerSystem>();
            var transform = server.System<SharedTransformSystem>();

            foreach (var item in overrideComp.ExtraItems)
            {
                var carried = server.EntMan.EntityQuery<MetaDataComponent>()
                    .Where(m => m.EntityPrototype?.ID == item.Id)
                    .Any(m => transform.ContainsEntity(mob, m.Owner) && containers.IsEntityInContainer(m.Owner));
                Assert.That(carried, $"{item} is carried");
            }

            var paper = server.EntMan.EntityQuery<Content.Shared.Paper.PaperComponent>()
                .Single(p => transform.ContainsEntity(mob, p.Owner));
            var stationCode = server.EntMan.GetComponent<Content.Server.Nuke.NukeComponent>(stationNuke).Code;
            var decoyCode = server.EntMan.GetComponent<Content.Server.Nuke.NukeComponent>(decoyNuke).Code;
            Assert.That(paper.Content, Does.Contain(stationCode), "the paper carries the station's nuke code");
            Assert.That(paper.Content, Does.Not.Contain(decoyCode), "and not some other nuke's");
        });
    }

    [Test]
    public async Task InSpaceTheShuttleStillComes()
    {
        var server = Pair.Server;
        var (rule, _, mapsBefore) = await StartAsync(planet: false);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.GetComponent<KsPlanetRuleOverrideComponent>(rule).Spot, Is.Null);
            Assert.That(server.EntMan.Count<MapComponent>(), Is.GreaterThan(mapsBefore), "the shuttle's map was loaded");
        });
    }
}
