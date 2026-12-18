using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Avaria;
using Content.Server.GameTicking;
using Content.Server.RoundEnd;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaAdsEvacuationTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, InLobby = true, Dirty = true };
    private static readonly EntProtoId Director = "KsAvariaEvacuationTestDirector";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsAvariaEvacuationTestDirector
  parent: BaseGameRule
  components:
  - type: KsAvariaDirector
    threats: [KsAvariaEvacuationTestAds]
    announcementDelay: 0.1
    disasterDelay: 0.2
- type: entity
  id: KsAvariaEvacuationTestAds
  parent: KsAvariaAds
  components:
  - type: KsAvariaRelayNetwork
    itemPool: [Crowbar]
";

    [Test]
    public async Task LosingLastRelayCallsFiveMinuteNonRecallableShuttle()
    {
        await Server.WaitPost(() => SEntMan.System<GameTicker>().StartRound(force: true));
        var map = await Pair.CreateTestMap();
        EntityUid station = default, director = default, relay = default;
        await Server.WaitAssertion(() =>
        {
            var ticker = SEntMan.System<GameTicker>();
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            var existing = new List<EntityUid>();
            var query = SEntMan.AllEntityQueryEnumerator<StationEventEligibleComponent>();
            while (query.MoveNext(out var uid, out _))
                existing.Add(uid);
            foreach (var uid in existing)
                SEntMan.RemoveComponent<StationEventEligibleComponent>(uid);
            SEntMan.System<SharedMapSystem>().SetTile(map.Grid, Vector2i.Zero, map.Tile.Tile);
            station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            relay = SEntMan.SpawnEntity("KsAvariaRelayComputer", map.GridCoords);
            director = ticker.AddGameRule(Director);
            Assert.That(ticker.StartGameRule(director), Is.True);
        });
        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Server.WaitRunTicks((int) tickRate);
        await Server.WaitAssertion(() =>
        {
            var roundEnd = SEntMan.System<RoundEndSystem>();
            Assert.That(roundEnd.IsRoundEndRequested(), Is.False);
            SEntMan.DeleteEntity(relay);
            Assert.That(roundEnd.IsRoundEndRequested(), Is.True);
            Assert.That(roundEnd.CantRecall, Is.True);
            Assert.That(roundEnd.ExpectedShuttleLength!.Value.TotalSeconds, Is.EqualTo(300).Within(0.01));
            roundEnd.CancelRoundEndCountdown(forceRecall: true);
            SEntMan.System<GameTicker>().EndGameRule(director);
            SEntMan.DeleteEntity(station);
        });
    }
}
