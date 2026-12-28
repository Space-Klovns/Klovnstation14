#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.DodgingEffect;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.DodgingEffect;

/// <summary>
///     The afterimages of someone dodging for longer than one effect lasts: old ones go as new ones come.
/// </summary>
[TestOf(typeof(DodgingEffectSystem))]
public sealed class KsDodgingEffectTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task TestAfterimagesOfALongBurstFadeByTheirOwnAge()
    {
        var map = await Pair.CreateTestMap();
        var tickRate = Server.ResolveDependency<IGameTiming>().TickRate;
        var duration = TimeSpan.FromSeconds(0.3);
        var durationTicks = (int)Math.Ceiling(duration.TotalSeconds * tickRate);
        EntityUid dodgerUid = default;

        await Server.WaitPost(() => dodgerUid = SEntMan.SpawnEntity(null, new EntityCoordinates(map.Grid, 0.5f, 0.5f)));

        for (var i = 0; i < durationTicks * 5; i++)
        {
            await Server.WaitPost(() => SEntMan.System<DodgingEffectSystem>().AddEffect(dodgerUid, TimeSpan.FromSeconds(0.01), duration));
            await Pair.RunTicksSync(1);
        }

        var clientUid = ToClientUid(dodgerUid);
        await Client.WaitAssertion(() =>
        {
            var component = CEntMan.GetComponent<DodgingEffectComponent>(clientUid);
            var curTime = Client.ResolveDependency<IGameTiming>().CurTime;
            Assert.That(component.Data, Has.Count.GreaterThan(2), "a client records where they have been");
            Assert.That(component.Data, Has.Count.LessThanOrEqualTo(durationTicks + 1), "one a tick at most, and none older than an effect lasts");
            Assert.That(DodgingEffectSystem.GetFade(component, component.Data[0], curTime),
                Is.GreaterThan(DodgingEffectSystem.GetFade(component, component.Data[^1], curTime)), "the oldest has faded the most");
        });

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<DodgingEffectComponent>(dodgerUid).Data, Is.Empty, "the server, which draws nothing, records nothing"));

        await Pair.RunTicksSync(durationTicks * 3);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.HasComponent<DodgingEffectComponent>(clientUid), Is.False, "the effect ends after the last dodge"));
    }
}
