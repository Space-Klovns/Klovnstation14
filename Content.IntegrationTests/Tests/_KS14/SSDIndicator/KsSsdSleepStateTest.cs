#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.Bed.Sleep;
using Content.Shared.CCVar;
using Content.Shared.SSDIndicator;
using Content.Shared.StatusEffectNew;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.SSDIndicator;

/// <summary>
///     What <see cref="SSDIndicatorSystem"/> keeps on a body, and what it sends.
/// </summary>
public sealed class KsSsdSleepStateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private readonly EntProtoId _bodyPrototype = "MobHuman";

    private async Task<EntityUid> SpawnBody()
    {
        var map = await Pair.CreateTestMap();
        EntityUid bodyUid = default;
        await Server.WaitPost(() => bodyUid = Server.EntMan.SpawnAttachedTo(_bodyPrototype, map.GridCoords));
        return bodyUid;
    }

    private bool IsForcedToSleep(EntityUid bodyUid)
        => Server.EntMan.System<StatusEffectsSystem>().HasStatusEffect(bodyUid, SSDIndicatorSystem.StatusEffectSSDSleeping);

    /// <summary>
    ///     A body put to sleep while SSD sleep was on is woken by its player coming back after it was turned off: the
    ///         effect has no duration, so nothing else would end it.
    /// </summary>
    [Test]
    public async Task TestReturningPlayerWakesAfterSsdSleepIsTurnedOff()
    {
        await OverrideCVar(Side.Server, CCVars.ICSSDSleep, true);
        await OverrideCVar(Side.Server, CCVars.ICSSDSleepTime, 1f);

        var bodyUid = await SpawnBody();
        await Pair.RunSeconds(3f);
        await Server.WaitAssertion(() => Assert.That(IsForcedToSleep(bodyUid),
            "control: an SSD body should be asleep by now"));

        await OverrideCVar(Side.Server, CCVars.ICSSDSleep, false);
        var session = await Pair.Server.AddDummySession();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, bodyUid));
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsForcedToSleep(bodyUid), Is.False, "the returning player is still forced to sleep");
            Assert.That(Server.EntMan.GetComponent<SSDIndicatorComponent>(bodyUid).FallAsleepTime, Is.EqualTo(TimeSpan.Zero));
        });
    }

    /// <summary>
    ///     A body that falls asleep long after it was last looked at does not then catch up a second of the wait on every
    ///         tick, sending its component each time.
    /// </summary>
    [Test]
    public async Task TestSleepingBodyIsNotDirtiedEveryTick()
    {
        await OverrideCVar(Side.Server, CCVars.ICSSDSleep, true);
        await OverrideCVar(Side.Server, CCVars.ICSSDSleepTime, 10f);

        var bodyUid = await SpawnBody();
        await Pair.RunSeconds(9f);
        await Server.WaitAssertion(() => Assert.That(IsForcedToSleep(bodyUid), Is.False, "control: it fell asleep early"));

        var changes = 0;
        var last = GameTick.Zero;
        await Server.WaitPost(() => last = Server.EntMan.GetComponent<SSDIndicatorComponent>(bodyUid).LastModifiedTick);
        for (var i = 0; i < Server.Timing.TickRate * 2; i++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                var modified = Server.EntMan.GetComponent<SSDIndicatorComponent>(bodyUid).LastModifiedTick;
                if (modified != last)
                    changes++;
                last = modified;
            });
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsForcedToSleep(bodyUid), "control: an SSD body should be asleep by now");
            // Falling asleep, and at most once more a second later.
            Assert.That(changes, Is.InRange(1, 2), "ticks on which the component was dirtied");
        });
    }
}
