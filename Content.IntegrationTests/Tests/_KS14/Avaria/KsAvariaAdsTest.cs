using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Avaria;
using Content.Server.GameTicking;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Containers;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaAdsTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;
    private static readonly EntProtoId TestDirector = "KsAvariaTestAdsDirector";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsAvariaTestAdsDirector
  parent: BaseGameRule
  components:
  - type: KsAvariaDirector
    threats: [KsAvariaTestAdsRule]
    announcementDelay: 0.2
    disasterDelay: 0.5
- type: entity
  id: KsAvariaTestAdsRule
  parent: KsAvariaAds
  components:
  - type: KsAvariaRelayNetwork
    requiredItems: 1
    itemPool: [Crowbar]
- type: entity
  id: KsAvariaTestAdsShelter
  components:
  - type: Transform
    anchored: true
  - type: ContainerContainer
    containers:
      occupants: !type:Container
";

    [Test]
    public async Task UplinkDisablesBatteryAndRecordsCrewSuccess()
    {
        var map = await Pair.CreateTestMap();
        EntityUid station = default, director = default, relay = default, threat = default;
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<SharedMapSystem>().SetTile(map.Grid, Vector2i.Zero, map.Tile.Tile);
            station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            relay = SEntMan.SpawnEntity("KsAvariaRelayComputer", map.GridCoords);
            var ticker = SEntMan.System<GameTicker>();
            director = ticker.AddGameRule(TestDirector);
            Assert.That(ticker.StartGameRule(director), Is.True);
            Assert.That(SEntMan.GetComponent<KsAvariaEvacuationComponent>(station).UseSafeSide, Is.False,
                "even a shuttle called before the warning must arrive in space");
            threat = SEntMan.GetComponent<KsAvariaDirectorComponent>(director).SelectedThreat!.Value;
        });
        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Server.WaitRunTicks((int) tickRate);
        await Server.WaitAssertion(() =>
        {
            var network = SEntMan.GetComponent<KsAvariaRelayNetworkComponent>(threat);
            Assert.That(network.Active, Is.True);
            Assert.That(SEntMan.System<KsAvariaRelaySystem>().Submit(relay, SEntMan.SpawnEntity("Crowbar", map.GridCoords)), Is.True);
            Assert.That(SEntMan.GetComponent<KsAvariaAdsComponent>(threat).Disabled, Is.True);
            Assert.That(SEntMan.GetComponent<KsAvariaDirectorComponent>(director).Outcome, Is.EqualTo(KsAvariaCrewOutcome.Succeeded));
            SEntMan.System<GameTicker>().EndGameRule(director);
            SEntMan.DeleteEntity(station);
        });
    }

    [Test]
    public async Task StrikeDestroysLocalFloorWithoutDeletingPeople()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 10; x++)
                for (var y = 0; y < 10; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            var station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var center = new EntityCoordinates(map.Grid.Owner, 5.5f, 5.5f);
            var person = SEntMan.SpawnEntity("MobHuman", center);
            var shelter = SEntMan.SpawnEntity("KsAvariaTestAdsShelter", center);
            var containers = SEntMan.System<SharedContainerSystem>();
            Assert.That(containers.Insert(person, containers.GetContainer(shelter, "occupants")), Is.True);
            SEntMan.System<KsAvariaAdsSystem>().Strike(center, 2f, station);
            var remaining = maps.GetAllTiles(map.Grid.Owner, map.Grid.Comp).ToArray();
            Assert.That(remaining.Length, Is.GreaterThan(0).And.LessThan(100));
            Assert.That(SEntMan.Deleted(person), Is.False);
            Assert.That(SEntMan.IsQueuedForDeletion(person), Is.False);
            Assert.That(SEntMan.GetComponent<TransformComponent>(person).ParentUid, Is.Not.EqualTo(shelter));
            SEntMan.DeleteEntity(station);
        });
    }
}
