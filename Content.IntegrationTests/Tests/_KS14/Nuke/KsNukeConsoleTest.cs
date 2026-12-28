#nullable enable
using Content.Shared.DoAfter;
using Content.IntegrationTests.Fixtures;
using Content.Server.Nuke;
using Content.Shared.Nuke;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Nuke;

/// <summary>
///     What a nuke takes from those working at it.
/// </summary>
[TestOf(typeof(NukeSystem))]
public sealed class KsNukeConsoleTest : GameTest
{
    private static readonly EntProtoId NukePrototype = "NuclearBomb";

    [Test]
    public async Task OnlyDigitsAreEntered()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var nukeUid = SEntMan.SpawnEntity(NukePrototype, testMap.GridCoords);
            var nukeComponent = SEntMan.GetComponent<NukeComponent>(nukeUid);
#pragma warning disable RA0002 // As with its disk in.
            nukeComponent.Status = NukeStatus.AWAIT_CODE;
#pragma warning restore RA0002

            SEntMan.EventBus.RaiseLocalEvent(nukeUid, new NukeKeypadMessage(7));
            SEntMan.EventBus.RaiseLocalEvent(nukeUid, new NukeKeypadMessage(1000));
            SEntMan.EventBus.RaiseLocalEvent(nukeUid, new NukeKeypadMessage(-1));
            Assert.That(nukeComponent.EnteredCode, Is.EqualTo("7"));
        });
    }

    /// <summary>
    ///     Two people can be disarming it at once, and it is only disarmed once.
    /// </summary>
    [Test]
    public async Task DisarmingADisarmedNukeIsNoDisarm()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var listenerSystem = SEntMan.System<KsNukeExplodedListenerSystem>();
            var countBefore = listenerSystem.DisarmedCount;
            var nukeUid = SEntMan.SpawnEntity(NukePrototype, testMap.GridCoords);
            SEntMan.System<NukeSystem>().ArmBomb(nukeUid);

            for (var i = 0; i < 2; i++)
            {
                var ev = new NukeDisarmDoAfterEvent();
                ev.DoAfter = new Content.Shared.DoAfter.DoAfter((ushort)i, new DoAfterArgs(SEntMan, nukeUid, 1f, ev, nukeUid, target: nukeUid), TimeSpan.Zero);
                SEntMan.EventBus.RaiseLocalEvent(nukeUid, ev);
            }

            Assert.That(listenerSystem.DisarmedCount - countBefore, Is.EqualTo(1));
        });
    }
}
