#nullable enable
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
";

    private const string Rule = "LoneOpsSpawn";

    /// <summary>
    ///     Loads the Dev station, on a planet if asked, and adds the lone op rule. Returns the rule and the station's
    ///         largest grid.
    /// </summary>
    private async Task<(EntityUid Rule, EntityUid StationGrid, int MapsBefore)> StartAsync(bool planet)
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetForce, planet ? "KsTestLoneOpPlanet" : string.Empty);

        EntityUid rule = default, stationGrid = default;
        var mapsBefore = 0;

        await server.WaitPost(() =>
        {
            var map = server.System<SharedMapSystem>();
            server.System<GameTicker>().LoadGameMap(server.ProtoMan.Index<GameMapPrototype>("Dev"), out var mapId);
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
            var halfExtent = MathF.Max(bounds.Width, bounds.Height) / 2f;
            var distance = (spot.Position - bounds.Center).Length() - halfExtent;
            Assert.That(distance, Is.InRange(overrideComp.MinDistance - 1f, overrideComp.MaxDistance + 1f), "out of sight of the station, but near");

            // Where the antag selection system asks, it is told that spot.
            var ev = new AntagSelectLocationEvent(
                (rule, server.EntMan.GetComponent<AntagSelectionComponent>(rule)),
                server.ProtoMan.Index<AntagSpecifierPrototype>("LoneOp"));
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
                server.ProtoMan.Index<AntagSpecifierPrototype>("LoneOp"));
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
