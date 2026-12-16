#nullable enable
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared.Actions;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     Client-side prediction of the clown car's occupancy and container: entry, exit and crash ejection all run in
///         shared code on the predicting client before the server's state confirms them.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarPredictionTest : KsClownCarConnectedTestBase
{
    private async Task<(bool ClientFirst, bool ServerIn)> WatchEntryPredictionAsync(EntityUid serverCar, int maxTicks)
    {
        var clientFirst = false;
        var serverIn = false;
        for (var tick = 0; tick < maxTicks && !serverIn; tick++)
        {
            await RunTicks(1);
            var clientIn = false;
            await Client.WaitPost(() => clientIn = ClientInCarContainer(serverCar, SPlayer) &&
                CEntMan.HasComponent<KsClownCarOccupantComponent>(CPlayer));
            await Server.WaitPost(() => serverIn = InCarContainer(serverCar, SPlayer));
            if (clientIn && !serverIn)
                clientFirst = true;
            if (serverIn)
                Assert.That(clientIn, "client agrees when the server enters");
        }

        return (clientFirst, serverIn);
    }

    [Test]
    public async Task ClientPredictsSelfEntryContainerOccupancyBeforeServer()
    {
        EntityUid car = default;
        await Server.WaitPost(() => car = SEntMan.SpawnEntity(Car, Origin.Offset(new Vector2(1f, 0f))));
        await RunTicks(10);

        var oldBias = await SetPredictTickBiasAsync(8);
        try
        {
            await DragDrop(Player, FromServer(car));
            var entryDelay = SEntMan.GetComponent<KsClownCarComponent>(car).EntryDelay;
            var maxTicks = (int)Math.Ceiling(entryDelay.TotalSeconds * STiming.TickRate) + 40;
            var (clientFirst, serverIn) = await WatchEntryPredictionAsync(car, maxTicks);
            Assert.That(serverIn, "the server eventually completes the drag-drop entry");
            Assert.That(clientFirst, "the client predicts its own occupancy/container before the server confirms it");
        }
        finally
        {
            await RestorePredictTickBiasAsync(oldBias);
        }
    }

    private async Task<EntityUid> SpawnCarWithPlayerDriverAsync()
    {
        EntityUid car = default;
        await Server.WaitPost(() =>
        {
            car = SEntMan.SpawnEntity(Car, Origin.Offset(new Vector2(1.5f, 0f)));
            var comp = SEntMan.GetComponent<KsClownCarComponent>(car);
            SEntMan.System<KsClownCarSystem>().ForceInsert((car, comp), SPlayer);
        });
        await RunTicks(10);
        return car;
    }

    [Test]
    public async Task ClientPredictsDriverExitFromContainerBeforeServer()
    {
        var car = await SpawnCarWithPlayerDriverAsync();
        var clientCar = ToClient(car);
        var action = SEntMan.GetComponent<KsClownCarComponent>(car).ExitActionEntity!.Value;
        var netAction = SEntMan.GetNetEntity(action);

        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientInCarContainer(car, SPlayer), "precondition: client knows the driver inside");
            var actionsSystem = CEntMan.System<SharedActionsSystem>();
            Assert.That(actionsSystem.GetActions(CPlayer).Any(owned => owned.Owner == ToClient(action)),
                "precondition: client has the exit action");
        });

        var stillInContainer = true;
        var driverPresent = true;
        var occupantPresent = true;
        var clientPlayer = ToClient(SPlayer);
        await Client.WaitPost(() =>
        {
            CEntMan.RaisePredictiveEvent(new RequestPerformActionEvent(netAction));
            var clientComp = CEntMan.GetComponent<KsClownCarComponent>(clientCar);
            stillInContainer = ClientContainerContains(clientCar, clientPlayer);
            driverPresent = clientComp.Driver != null;
            occupantPresent = CEntMan.HasComponent<KsClownCarOccupantComponent>(clientPlayer);
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(stillInContainer, Is.False, "client predicts the driver out of the container");
            Assert.That(driverPresent, Is.False, "client predicts driver cleared");
            Assert.That(occupantPresent, Is.False, "client predicts the occupant component removed");
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(InCarContainer(car, SPlayer), "server still has the driver inside before processing the action");
            Assert.That(SEntMan.GetComponent<KsClownCarComponent>(car).Driver, Is.EqualTo(SPlayer));
        });

        await RunTicks(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(InCarContainer(car, SPlayer), Is.False, "server ends with the driver out");
            Assert.That(SEntMan.GetComponent<KsClownCarComponent>(car).Driver, Is.Null);
        });
    }
}
