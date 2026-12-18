using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Avaria;
using Content.Server.GameTicking;
using Content.Shared.GameTicking;
using Robust.Shared.GameObjects;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaPresetStartTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, InLobby = true, Dirty = true, Map = "KsAvariaSaltern" };

    [Test]
    public async Task ActualPresetStartsWithSelectedDisasterWithoutAutomaticMapChanges()
    {
        await Server.WaitPost(() => SEntMan.System<GameTicker>().SetGamePreset("KsAvaria"));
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
            var destinations = SEntMan.AllEntityQueryEnumerator<KsAvariaEvacuationComponent>();
            Assert.That(destinations.MoveNext(out _, out _), Is.True,
                "the disaster's shuttle destination must already be configured at round start");
        });
    }
}
