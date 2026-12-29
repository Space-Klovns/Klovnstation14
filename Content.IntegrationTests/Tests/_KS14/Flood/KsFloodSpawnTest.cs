#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.SpawnPicker;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Overseer;
using Content.Server.GameTicking;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Station.Systems;
using Content.Shared.Actions;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mind;
using Content.Shared.Station;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// Where an outbreak starts, from the game rule to the ghost role being taken.
/// </summary>
[TestOf(typeof(KsFloodOutbreakRuleSystem))]
public sealed class KsFloodSpawnRuleTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _human = "MobHuman";

    private const string ShortOutbreak = "KsTestFloodShortOutbreak";
    private const string RuleSpawner = "KsTestFloodRuleSpawner";

    private const float MinCrewDistance = 10f;
    private const int OutbreakSeconds = 6;

    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  parent: KsFloodOutbreak
  id: {ShortOutbreak}
  components:
  - type: StationEvent
    duration: {OutbreakSeconds}
    maxDuration: {OutbreakSeconds}
  - type: KsFloodOutbreakRule
    spawner: {RuleSpawner}

- type: entity
  parent: KsFloodScoutSpawner
  id: {RuleSpawner}
  components:
  - type: KsFloodScoutRole
    followerPrototype: KsFloodCombat
    retryInterval: 1
    site:
      minCrewDistance: {MinCrewDistance}
      fallbackCrewDistance: 7
      sightRange: 20
";

    private readonly EntProtoId _shortOutbreak = ShortOutbreak;

    // Crew in a small room see all of it, so no place is ever fair.
    [Test]
    public async Task TheLastAttemptTakesAnUnfairPlace()
    {
        var map = await Pair.CreateTestMap();
        var session = await Server.AddDummySession();
        await Server.WaitPost(() =>
        {
            KsSpawnTestRoom.Lay(SEntMan, map.Grid, map.Tile.Tile, 5, 1);
            var stationSystem = SEntMan.System<StationSystem>();
            stationSystem.InitializeNewStation(new StationConfig { StationPrototype = "StandardNanotrasenStation" },
                new[] { map.Grid.Owner });
        });
        await RunTicksSync(5);
        await Server.WaitPost(() =>
        {
            KsSpawnTestRoom.SetBreathable(SEntMan, map.MapUid, map.Grid);
            var crewUid = KsSpawnTestRoom.Spawn(SEntMan, map.Grid, _human, 0, 0);
            Server.PlayerMan.SetAttachedEntity(session, crewUid);
            var gameTicker = SEntMan.System<GameTicker>();
            var ruleUid = gameTicker.AddGameRule(_shortOutbreak);
            SEntMan.GetComponent<GameRuleComponent>(ruleUid).Delay = null;
            gameTicker.StartGameRule(ruleUid);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.AllEntities<KsFloodScoutRoleComponent>().Count(), Is.Zero,
                "precondition: an early attempt should keep to the rules"));

        await RunSeconds(OutbreakSeconds + 2);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.AllEntities<KsFloodScoutRoleComponent>().Count(), Is.EqualTo(1),
                "The outbreak was lost."));
    }

    [Test]
    public async Task TheRulePlacesOneSpawnerWhichMovesAwayFromCrewWhenTaken()
    {
        var map = await Pair.CreateTestMap();
        var session = await Server.AddDummySession();
        await Server.WaitPost(() =>
        {
            KsSpawnTestRoom.Lay(SEntMan, map.Grid, map.Tile.Tile, 60, 1);
            KsSpawnTestRoom.SetBreathable(SEntMan, map.MapUid, map.Grid);
            var stationSystem = SEntMan.System<StationSystem>();
            stationSystem.InitializeNewStation(new StationConfig { StationPrototype = "StandardNanotrasenStation" },
                new[] { map.Grid.Owner });
        });
        await RunTicksSync(5);
        await Server.WaitPost(() =>
        {
            KsSpawnTestRoom.SetBreathable(SEntMan, map.MapUid, map.Grid);
            var gameTicker = SEntMan.System<GameTicker>();
            var ruleUid = gameTicker.AddGameRule(_shortOutbreak);
            SEntMan.GetComponent<GameRuleComponent>(ruleUid).Delay = null;
            gameTicker.StartGameRule(ruleUid);
        });
        await RunTicksSync(5);

        var spawner = EntityUid.Invalid;
        var crewTile = Vector2i.Zero;
        await Server.WaitAssertion(() =>
        {
            var spawners = SEntMan.AllEntities<KsFloodScoutRoleComponent>().ToList();
            Assert.That(spawners, Has.Count.EqualTo(1));
            spawner = spawners[0];
            crewTile = TileOf(spawner, map.Grid);
            var crewUid = KsSpawnTestRoom.Spawn(SEntMan, map.Grid, _human, crewTile.X, 0);
            Server.PlayerMan.SetAttachedEntity(session, crewUid);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var take = new TakeGhostRoleEvent(ServerSession!);
            SEntMan.EventBus.RaiseLocalEvent(spawner, ref take);

            var scouts = SEntMan.AllEntities<KsFloodScoutComponent>().ToList();
            Assert.That(scouts, Has.Count.EqualTo(1));
            Assert.That(Math.Abs(TileOf(scouts[0], map.Grid).X - crewTile.X), Is.GreaterThanOrEqualTo((int)MinCrewDistance));

            Assert.That(SEntMan.System<KsFloodHiveSystem>().TryGetHive(out var hive), Is.True);
            Assert.That(SComp<KsFloodOutcomeComponent>(hive).FromRule, Is.True, "The outbreak should count as the rule's.");
        });
    }

    private Vector2i TileOf(EntityUid uid, Entity<MapGridComponent> grid)
        => SEntMan.System<SharedMapSystem>().TileIndicesFor(grid, grid, SEntMan.GetComponent<TransformComponent>(uid).Coordinates);
}

[TestOf(typeof(KsFloodSpawnSiteSystem))]
public sealed class KsFloodSpawnPlacementTest : InteractionTest
{
    private const string TestScout = "KsTestFloodSiteScout";
    private const string TestSite = "KsTestFloodSiteSpawner";

    private const int PlaceSeconds = 4;
    private const int AbandonSeconds = 3;

    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  parent: KsFloodScout
  id: {TestScout}
  components:
  - type: KsFloodScout
    siteSpawner: {TestSite}
    placeTime: {PlaceSeconds}
    placeWarningTime: 2
    abandonDelay: {AbandonSeconds}

- type: entity
  id: {TestSite}
  components:
  - type: KsFloodScoutRole
    followerPrototype: KsFloodScout
    retryInterval: 1
    site:
      secureAccess:
      - Armory
";

    private readonly EntProtoId _secureDoor = "AirlockArmoryLocked";

    protected override string PlayerPrototype => TestScout;

    // A wide open room on the scout's side, and whatever a test walls off.
    private async Task Build()
    {
        await Server.WaitPost(() =>
        {
            KsSpawnTestRoom.Lay(SEntMan, MapData.Grid, MapData.Tile.Tile, 12, 3);
            KsSpawnTestRoom.SetBreathable(SEntMan, MapData.MapUid, MapData.Grid);
            // A real station: the census announces to whatever station the carpet is on.
            SEntMan.System<StationSystem>().InitializeNewStation(
                new StationConfig { StationPrototype = "StandardNanotrasenStation" },
                new[] { MapData.Grid.Owner });
            var mindSystem = SEntMan.System<SharedMindSystem>();
            if (!mindSystem.TryGetMind(SPlayer, out _, out _))
                mindSystem.TransferTo(mindSystem.CreateMind(ServerSession.UserId), SPlayer);
        });
    }

    [Test]
    public async Task PlacingIsRefusedInASecureRoom()
    {
        await Build();
        var doors = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            for (var y = 0; y < 3; y++)
                doors.Add(KsSpawnTestRoom.Spawn(SEntMan, MapData.Grid, _secureDoor, 3, y));

            var mapSystem = SEntMan.System<SharedMapSystem>();
            Transform.SetCoordinates(SPlayer, mapSystem.GridTileToLocal(MapData.Grid, MapData.Grid, new Vector2i(1, 1)));
        });
        await RunTicks(10);
        await Server.WaitAssertion(() =>
        {
            var place = new KsFloodPlaceActionEvent { Performer = SPlayer };
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, (object)place);
            Assert.That(place.Handled, Is.False);

            foreach (var doorUid in doors)
                SEntMan.DeleteEntity(doorUid);
        });
        await RunTicks(10);
        await Server.WaitAssertion(() =>
        {
            var place = new KsFloodPlaceActionEvent { Performer = SPlayer };
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, (object)place);
            Assert.That(place.Handled, Is.True, "control: only the doors stood in the way");
        });
    }

    [Test]
    public async Task AScoutThatRunsOutOfTimeIsPlaced()
    {
        await Build();
        var scoutUid = SPlayer;
        await RunSeconds(PlaceSeconds + 3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(scoutUid), Is.False);
            Assert.That(SEntMan.AllEntities<KsFloodOverseerComponent>().Count(), Is.EqualTo(1));
        });
    }

    // Disconnecting leaves the mind on the scout; ghosting takes it away.
    [TestCase(false)]
    [TestCase(true)]
    public async Task AnAbandonedScoutIsPlaced(bool ghosted)
    {
        await Build();
        var scoutUid = SPlayer;
        var mindUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var mindSystem = SEntMan.System<SharedMindSystem>();
            Assert.That(mindSystem.TryGetMind(scoutUid, out mindUid, out _));
            if (ghosted)
                mindSystem.TransferTo(mindUid, null);

            Server.PlayerMan.SetAttachedEntity(ServerSession, null);
        });

        await RunSeconds(AbandonSeconds + 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(scoutUid), Is.False);
            var overseers = SEntMan.AllEntities<KsFloodOverseerComponent>().ToList();
            Assert.That(overseers, Has.Count.EqualTo(1), "The outbreak was lost with its scout.");
            if (ghosted)
                Assert.That(SEntMan.HasComponent<GhostTakeoverAvailableComponent>(overseers[0]), Is.True);
            else
                Assert.That(SEntMan.System<SharedMindSystem>().GetMind(overseers[0]), Is.EqualTo(mindUid));
        });
    }
}

[TestOf(typeof(KsFloodScoutSystem))]
public sealed class KsFloodScoutRetryTest : InteractionTest
{
    private const string NowhereScout = "KsTestFloodNowhereScout";
    private const string NowhereSpawner = "KsTestFloodNowhereSpawner";

    // Nothing is sampled, so no place is ever found.
    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {NowhereSpawner}
  components:
  - type: KsFloodScoutRole
    followerPrototype: KsFloodScout
    retryInterval: 0.5
    site:
      randomCandidates: 0

- type: entity
  parent: KsFloodScout
  id: {NowhereScout}
  components:
  - type: KsFloodScout
    siteSpawner: {NowhereSpawner}
    abandonDelay: 1
    placeTime: 300
    lastResortAfter: 1000
";

    protected override string PlayerPrototype => NowhereScout;

    [Test]
    public async Task AFailedPlacementKeepsThePlayersDeadline()
    {
        await Server.WaitPost(() => SEntMan.System<StationSystem>().InitializeNewStation(
            new StationConfig { StationPrototype = "StandardNanotrasenStation" },
            new[] { MapData.Grid.Owner }));
        await RunTicks(5);

        var scoutUid = SPlayer;
        TimeSpan? deadline = null;
        await Server.WaitPost(() =>
        {
            deadline = SEntMan.GetComponent<KsFloodScoutComponent>(scoutUid).PlaceBy;
            Server.PlayerMan.SetAttachedEntity(ServerSession, null);
        });
        Assert.That(deadline, Is.Not.Null);

        await RunSeconds(3);
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, scoutUid));
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            var scoutComponent = SEntMan.GetComponent<KsFloodScoutComponent>(scoutUid);
            Assert.That(scoutComponent.NextPlaceAttempt, Is.GreaterThan(TimeSpan.Zero), "precondition: never tried");
            Assert.That(scoutComponent.PlaceBy, Is.EqualTo(deadline), "The player's time was cut short.");
        });
    }

    [Test]
    public async Task AnAbandonedScoutWithNowhereFairStillBecomesTheOverseer()
    {
        await Server.WaitPost(() => SEntMan.System<StationSystem>().InitializeNewStation(
            new StationConfig { StationPrototype = "StandardNanotrasenStation" },
            new[] { MapData.Grid.Owner }));
        await RunTicks(5);

        var scoutUid = SPlayer;
        await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // The fixture's scout never relents, so the other test can watch it retry.
            SEntMan.GetComponent<KsFloodScoutComponent>(scoutUid).LastResortAfter = 2;
#pragma warning restore RA0002
            Server.PlayerMan.SetAttachedEntity(ServerSession, null);
        });

        await RunSeconds(6);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(scoutUid), Is.True, "The scout never stopped looking.");
            Assert.That(SEntMan.AllEntities<MetaDataComponent>()
                    .Count(entity => entity.Comp.EntityPrototype?.ID == _overseer.Id),
                Is.EqualTo(1));
        });
    }

    private readonly EntProtoId _overseer = "KsFloodOverseer";

    [Test]
    public async Task ARefusedAttemptIsDelayedToo()
    {
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var actionsSystem = SEntMan.System<SharedActionsSystem>();
            var actionEntity = actionsSystem.GetActions(SPlayer)
                .Single(action => SEntMan.GetComponent<MetaDataComponent>(action).EntityPrototype?.ID == _placeAction.Id);
            var useDelay = TimeSpan.FromSeconds(10);
            actionsSystem.SetUseDelay(actionEntity.AsNullable(), useDelay);
            // No station, so the attempt is refused.
            actionsSystem.PerformAction(SPlayer, actionEntity);
            Assert.That(SEntMan.EntityExists(SPlayer), Is.True);
            var cooldown = actionEntity.Comp.Cooldown;
            Assert.That(cooldown, Is.Not.Null);
            Assert.That(cooldown!.Value.End - cooldown.Value.Start, Is.EqualTo(useDelay));
        });
    }

    private readonly EntProtoId _placeAction = "KsFloodActionPlace";
}
