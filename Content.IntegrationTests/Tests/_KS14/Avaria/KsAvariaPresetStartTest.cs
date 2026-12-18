using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Avaria;
using Content.Server.GameTicking;
using Content.Server.Station.Systems;
using Content.Shared.GameTicking;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaPresetStartTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, InLobby = true, Dirty = true, Map = "KsAvariaSaltern" };

    [Test]
    public async Task ActualPresetStartsWithCrewAndSelectedDisaster()
    {
        await Server.WaitPost(() => SEntMan.System<GameTicker>().SetGamePreset("KsAvaria"));
        await Client.WaitPost(() => Client.Resolve<IConsoleHost>().ExecuteCommand("toggleready True"));
        await Pair.RunTicksSync(10);
        await Server.WaitPost(() => SEntMan.System<GameTicker>().StartRound(force: true));
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var ticker = SEntMan.System<GameTicker>();
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(ticker.CurrentPreset?.ID, Is.EqualTo("KsAvaria"));
            var directors = SEntMan.AllEntityQueryEnumerator<KsAvariaDirectorComponent>();
            Assert.That(directors.MoveNext(out var rule, out var director), Is.True);
            Assert.That(ticker.IsGameRuleActive(rule), Is.True);
            Assert.That(director.SelectedThreat, Is.Not.Null);
            Assert.That(ticker.IsGameRuleActive(director.SelectedThreat!.Value), Is.False);
            var relays = SEntMan.AllEntityQueryEnumerator<KsAvariaRelayComponent>();
            Assert.That(relays.MoveNext(out _, out _), Is.True);
            Assert.That(ServerSession!.AttachedEntity, Is.Not.Null);
            Assert.That(SEntMan.HasComponent<KsAirConsumptionComponent>(ServerSession.AttachedEntity), Is.True);
            var station = SEntMan.System<StationSystem>().GetOwningStation(ServerSession.AttachedEntity!.Value);
            Assert.That(station, Is.Not.Null);
            Assert.That(SEntMan.HasComponent<KsAvariaEvacuationComponent>(station), Is.True,
                "the disaster's shuttle destination must already be configured at round start");
        });
    }
}
