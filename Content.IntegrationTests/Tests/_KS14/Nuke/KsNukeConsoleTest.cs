#nullable enable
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
}
