#nullable enable
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Content.Server._KS14.CrewVehicle.View;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     What a crew vehicle's outside viewers cost a player in the lobby: nothing. A session with no body has no viewer, no
///         view subscription and is sent none of the vehicle, whatever it was doing a moment before.
/// </summary>
/// <remarks>
///     A viewer exists for an occupant that has a player attached (<see cref="KsCrewVehicleOutsidePvsSystem"/>) and goes
///         with the attachment, so a session sent to the lobby, which detaches it from its body, takes it down. The engine's
///         PVS builds a session's view points only from its attached entity and its view subscriptions, so a lobby session
///         has none and costs the sweep nothing.
/// </remarks>
[TestFixture]
[TestOf(typeof(KsCrewVehicleOutsidePvsSystem))]
public sealed class KsCrewVehicleLobbyViewTest : KsCrewVehicleViewTestBase
{
    private static readonly EntProtoId ZLevelSubscriberPrototype = "KsZLevelViewSubscriber";

    private int CountOf(EntProtoId prototype)
    {
        return SEntMan.AllEntities<MetaDataComponent>()
            .Count(entity => entity.Comp.EntityPrototype?.ID == prototype.Id);
    }

    [Test]
    public async Task ASessionSentToTheLobbyHasNoViewerAndIsSentNothing()
    {
        var scene = await SetUpVehicleAsync(levelBelow: true);
        var mob = await EnterAsPlayerAsync(scene);
        var near = await SpawnMarkerAsync(scene, 2f);
        await Pair.RunTicksSync(SettleTicks);

        var hullNetEntity = SEntMan.GetNetEntity(scene.Hull);
        Assert.That(await ClientHasAsync(hullNetEntity), Is.True, "precondition: seated inside, they are sent the hull");
        Assert.That(await ClientHasAsync(near), Is.True, "precondition: and what is beside it");

        // What one occupant costs the server while in the vehicle, for the record.
        var viewersInside = 0;
        var subscribersInside = 0;
        await Server.WaitPost(() =>
        {
            viewersInside = CountOf(ViewerPrototype);
            subscribersInside = CountOf(ZLevelSubscriberPrototype);
            TestContext.Out.WriteLine($"in the vehicle: {viewersInside} viewer(s), {subscribersInside} z-level subscriber(s), " +
                                      $"{ServerSession!.ViewSubscriptions.Count} view subscription(s)");
        });
        Assert.That(viewersInside, Is.EqualTo(1), "precondition: one viewer for the one occupant with a player");
        Assert.That(subscribersInside, Is.GreaterThan(0),
            "precondition: with a level below, the occupant has z-level subscribers, or the checks below on them pass as 0 == 0");

        // To the lobby: no body.
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, null));
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSession!.AttachedEntity, Is.Null, "precondition: in the lobby");
            Assert.That(ServerSession.ViewSubscriptions, Is.Empty, "no view subscription left behind");
            Assert.That(CountOf(ViewerPrototype), Is.Zero, "no viewer entity left behind");
            Assert.That(CountOf(ZLevelSubscriberPrototype), Is.Zero, "nor any z-level subscriber that followed it");
            Assert.That(SEntMan.HasComponent<KsCrewVehicleOutsideViewComponent>(mob), Is.False);
        });

        Assert.That(await ClientHasAsync(hullNetEntity), Is.False, "the lobby is sent none of the vehicle");
        Assert.That(await ClientHasAsync(near), Is.False, "nor anything beside it");

        // Back in, as a player rejoining the body: the viewer is made again.
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, mob));
        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(CountOf(ViewerPrototype), Is.EqualTo(viewersInside), "attached again: one viewer, no more");
            Assert.That(CountOf(ZLevelSubscriberPrototype), Is.EqualTo(subscribersInside));
        });
    }
}
