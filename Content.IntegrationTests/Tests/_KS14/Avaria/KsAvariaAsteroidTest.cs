using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Avaria;
using Content.Server.GameTicking;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared.Station.Components;
using Robust.Shared.Containers;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaAsteroidTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;
    private readonly EntProtoId _rule = "KsAvariaTestAsteroid";
    private readonly EntProtoId _shelter = "KsAvariaTestShelter";
    private readonly EntProtoId _jagged = "KsAvariaTestAsteroidJagged";
    private readonly EntProtoId _split = "KsAvariaTestAsteroidSplit";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsAvariaTestAsteroid
  parent: BaseGameRule
  components:
  - type: KsAvariaThreat
  - type: KsAvariaAsteroid
    forcedDirection: West
    sweepDuration: 2
    burstInterval: 0.5
    jaggedness: 0

- type: entity
  id: KsAvariaTestShelter
  components:
  - type: Transform
    anchored: true
  - type: ContainerContainer
    containers:
      occupants: !type:Container

- type: entity
  id: KsAvariaTestAsteroidEast
  parent: KsAvariaTestAsteroid
  components:
  - type: KsAvariaAsteroid
    forcedDirection: East

- type: entity
  id: KsAvariaTestAsteroidSouth
  parent: KsAvariaTestAsteroid
  components:
  - type: KsAvariaAsteroid
    forcedDirection: South

- type: entity
  id: KsAvariaTestAsteroidNorth
  parent: KsAvariaTestAsteroid
  components:
  - type: KsAvariaAsteroid
    forcedDirection: North

- type: entity
  id: KsAvariaTestAsteroidJagged
  parent: KsAvariaTestAsteroid
  components:
  - type: KsAvariaAsteroid
    jaggedness: 2

- type: entity
  id: KsAvariaTestAsteroidSplit
  parent: KsAvariaTestAsteroid
  components:
  - type: KsAvariaAsteroid
    sweepDuration: 4

- type: entity
  id: KsAvariaTestAsteroidDirector
  parent: BaseGameRule
  components:
  - type: KsAvariaDirector
    threats: [KsAvariaTestAsteroid]
    announcementDelay: 30
    disasterDelay: 60
";

    [Test]
    public async Task SafeShuttleSideIsChosenBeforeWarning()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<SharedMapSystem>().SetTile(map.Grid, Vector2i.Zero, map.Tile.Tile);
            var station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var ticker = SEntMan.System<GameTicker>();
            EntProtoId prototype = "KsAvariaTestAsteroidDirector";
            var director = ticker.AddGameRule(prototype);
            Assert.That(ticker.StartGameRule(director), Is.True);
            var destination = SEntMan.GetComponent<KsAvariaEvacuationComponent>(station);
            Assert.That(destination.UseSafeSide, Is.True);
            Assert.That(destination.SafeDirection.X, Is.GreaterThan(0));
            Assert.That(SEntMan.GetComponent<KsAvariaDirectorComponent>(director).Announced, Is.False);
            ticker.EndGameRule(director);
            SEntMan.DeleteEntity(station);
        });
    }

    [Test]
    public async Task FrontAdvancesInBurstsAndReleasesShelteredMobs()
    {
        var map = await Pair.CreateTestMap();
        EntityUid station = default, rule = default, mob = default, shelter = default, visual = default;
        var initialVisualX = 0f;
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 6; x++)
                for (var y = 0; y < 3; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            shelter = SEntMan.SpawnEntity(_shelter, new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f));
            mob = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f));
            var containers = SEntMan.System<SharedContainerSystem>();
            Assert.That(containers.Insert(mob, containers.GetContainer(shelter, "occupants")), Is.True);
            var ticker = SEntMan.System<GameTicker>();
            rule = ticker.AddGameRule(_rule);
            Assert.That(SEntMan.GetComponent<KsAvariaThreatComponent>(rule).Announcement,
                Is.EqualTo("ks-avaria-asteroid-warning-west"));
            Assert.That(ticker.StartGameRule(rule), Is.True);
            var asteroid = SEntMan.GetComponent<KsAvariaAsteroidComponent>(rule);
            Assert.That(asteroid.Visuals.Count, Is.EqualTo(3));
            visual = asteroid.Visuals[1];
            initialVisualX = SEntMan.System<SharedTransformSystem>().GetWorldPosition(visual).X;
            Assert.That(maps.GetAllTiles(map.Grid.Owner, map.Grid.Comp).Count(), Is.EqualTo(18));
        });

        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Server.WaitRunTicks((int) (1.1f * tickRate));
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var tiles = maps.GetAllTiles(map.Grid.Owner, map.Grid.Comp).ToArray();
            Assert.That(tiles.Length, Is.GreaterThan(0).And.LessThan(18));
            Assert.That(tiles.All(tile => tile.GridIndices.X >= 2), Is.True, "the front must advance from the west");
            Assert.That(SEntMan.System<SharedTransformSystem>().GetWorldPosition(visual).X, Is.GreaterThan(initialVisualX));
            Assert.That(SEntMan.Deleted(shelter), Is.True);
            Assert.That(SEntMan.Deleted(mob), Is.False);
            Assert.That(SEntMan.GetComponent<TransformComponent>(mob).ParentUid, Is.Not.EqualTo(shelter));
        });

        await Server.WaitRunTicks((int) (1.5f * tickRate));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(mob), Is.False);
            Assert.That(SEntMan.Deleted(map.Grid.Owner) ||
                        !SEntMan.System<SharedMapSystem>().GetAllTiles(map.Grid.Owner, map.Grid.Comp).Any(), Is.True);
            SEntMan.System<GameTicker>().EndGameRule(rule);
            Assert.That(SEntMan.IsQueuedForDeletion(visual), Is.True);
            SEntMan.DeleteEntity(station);
        });
    }

    [TestCase("KsAvariaTestAsteroidEast", "ks-avaria-asteroid-warning-east")]
    [TestCase("KsAvariaTestAsteroidSouth", "ks-avaria-asteroid-warning-south")]
    [TestCase("KsAvariaTestAsteroidNorth", "ks-avaria-asteroid-warning-north")]
    public async Task DirectionMatchesWarningAndDestroyedSide(string prototype, string warning)
    {
        var map = await Pair.CreateTestMap();
        EntityUid station = default, rule = default;
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 6; x++)
                for (var y = 0; y < 6; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var ticker = SEntMan.System<GameTicker>();
            rule = ticker.AddGameRule(prototype);
            Assert.That(SEntMan.GetComponent<KsAvariaThreatComponent>(rule).Announcement, Is.EqualTo(warning));
            Assert.That(ticker.StartGameRule(rule), Is.True);
        });
        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Server.WaitRunTicks((int) (1.1f * tickRate));
        await Server.WaitAssertion(() =>
        {
            var tiles = SEntMan.System<SharedMapSystem>().GetAllTiles(map.Grid.Owner, map.Grid.Comp).ToArray();
            Assert.That(tiles.Length, Is.GreaterThan(0).And.LessThan(36));
            var correct = prototype switch
            {
                "KsAvariaTestAsteroidEast" => tiles.All(tile => tile.GridIndices.X <= 3),
                "KsAvariaTestAsteroidSouth" => tiles.All(tile => tile.GridIndices.Y >= 2),
                _ => tiles.All(tile => tile.GridIndices.Y <= 3),
            };
            Assert.That(correct, Is.True);
            SEntMan.System<GameTicker>().EndGameRule(rule);
            SEntMan.DeleteEntity(station);
        });
    }

    [Test]
    public async Task FrontHasPersistentJaggedBands()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 6; x++)
                for (var y = 0; y < 12; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            var station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var ticker = SEntMan.System<GameTicker>();
            var rule = ticker.AddGameRule(_jagged);
            Assert.That(ticker.StartGameRule(rule), Is.True);
            var asteroid = SEntMan.GetComponent<KsAvariaAsteroidComponent>(rule);
            Assert.That(asteroid.EdgeOffsets.Count, Is.EqualTo(12));
            Assert.That(asteroid.EdgeOffsets.Values.Distinct().Count(), Is.GreaterThan(1));
            var offsets = asteroid.EdgeOffsets.OrderBy(pair => pair.Key).ToArray();
            for (var i = 1; i < offsets.Length; i++)
                Assert.That(Math.Abs(offsets[i].Value - offsets[i - 1].Value), Is.LessThanOrEqualTo(1f));
            foreach (var (band, visual) in asteroid.Visuals)
            {
                var position = SEntMan.System<SharedTransformSystem>().GetWorldPosition(visual);
                Assert.That(position.X, Is.EqualTo(asteroid.Front + asteroid.EdgeOffsets[band]).Within(0.001f));
            }
            var firstVisual = asteroid.Visuals.Values.First();
            SEntMan.RemoveComponent<KsAvariaAsteroidComponent>(rule);
            Assert.That(SEntMan.IsQueuedForDeletion(firstVisual), Is.True);
            ticker.EndGameRule(rule);
            SEntMan.DeleteEntity(station);
        });
    }

    [Test]
    public async Task FrontContinuesAcrossStationFragments()
    {
        await OverrideCVar(Side.Server, CVars.GridSplitting, true);
        var map = await Pair.CreateTestMap();
        EntityUid station = default, rule = default;
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            // Two long arms joined on the west. The first half of the sweep cuts their only connection.
            // Build the connector first so the already-initialized grid never has disconnected islands during setup.
            for (var y = 0; y < 5; y++)
                maps.SetTile(map.Grid, new Vector2i(1, y), map.Tile.Tile);
            for (var x = 0; x < 6; x++)
            {
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
                maps.SetTile(map.Grid, new Vector2i(x, 4), map.Tile.Tile);
            }

            station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var ticker = SEntMan.System<GameTicker>();
            rule = ticker.AddGameRule(_split);
            Assert.That(ticker.StartGameRule(rule), Is.True);
        });
        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Server.WaitRunTicks((int) (2.1f * tickRate));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<StationDataComponent>(station).Grids.Count, Is.GreaterThanOrEqualTo(2),
                "the front should split the two arms into station fragments");
        });
        await Server.WaitRunTicks((int) (2.5f * tickRate));
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var remaining = SEntMan.GetComponent<StationDataComponent>(station).Grids
                .Where(SEntMan.EntityExists)
                .Sum(grid => maps.GetAllTiles(grid, SEntMan.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(grid)).Count());
            Assert.That(remaining, Is.Zero, "the front must continue onto every fragment");
            SEntMan.System<GameTicker>().EndGameRule(rule);
            SEntMan.DeleteEntity(station);
        });
    }
}
