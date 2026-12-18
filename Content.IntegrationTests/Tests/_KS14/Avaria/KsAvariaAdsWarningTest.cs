using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Avaria;
using Content.Server.GameTicking;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared.Mind;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaAdsWarningTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };
    private static readonly EntProtoId Director = "KsAvariaWarningTestDirector";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsAvariaWarningTestDirector
  parent: BaseGameRule
  components:
  - type: KsAvariaDirector
    threats: [KsAvariaWarningTestAds]
    announcementDelay: 0.1
    disasterDelay: 0.2
- type: entity
  id: KsAvariaWarningTestAds
  parent: KsAvariaAds
  components:
  - type: KsAvariaAds
    shotInterval: 0.4
    warningTime: 1.0
    blastRadius: 2
  - type: KsAvariaRelayNetwork
    itemPool: [Crowbar]
";

    [Test]
    public async Task BatteryWarnsBeforeStrikingNearPlayer()
    {
        var map = await Pair.CreateTestMap();
        EntityUid station = default, director = default, threat = default, person = default;
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 10; x++)
                for (var y = 0; y < 10; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            SEntMan.SpawnEntity("KsAvariaRelayComputer", new EntityCoordinates(map.Grid.Owner, 1.5f, 1.5f));
            person = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid.Owner, 5.5f, 5.5f));
            var minds = SEntMan.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(ServerSession!.UserId), person);
            var ticker = SEntMan.System<GameTicker>();
            director = ticker.AddGameRule(Director);
            Assert.That(ticker.StartGameRule(director), Is.True);
            threat = SEntMan.GetComponent<KsAvariaDirectorComponent>(director).SelectedThreat!.Value;
        });
        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Server.WaitRunTicks((int) (0.9f * tickRate));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<KsAvariaAdsComponent>(threat).Target, Is.Not.Null);
            Assert.That(SEntMan.System<SharedMapSystem>().GetAllTiles(map.Grid.Owner, map.Grid.Comp).Count(), Is.EqualTo(100));
        });
        await Server.WaitRunTicks((int) (1.1f * tickRate));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedMapSystem>().GetAllTiles(map.Grid.Owner, map.Grid.Comp).Count(), Is.LessThan(100));
            Assert.That(SEntMan.Deleted(person), Is.False);
            SEntMan.System<GameTicker>().EndGameRule(director);
            SEntMan.DeleteEntity(station);
        });
    }
}
