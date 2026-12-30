using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.FpvDrone;
using Content.Shared._KS14.RemoteDrone;
using Content.Shared.DeviceLinking.Events;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.FpvDrone;

[TestFixture]
[TestOf(typeof(SharedFpvDroneSystem))]
public sealed class KsFpvDronePayloadTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _drone = "RemoteDroneFpv";
    private readonly EntProtoId _payload = "KsFpvDronePayloadTestItem";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsFpvDronePayloadTestItem
";

    [Test]
    public async Task OnlyTheTriggerPortDropsThePayload()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var droneUid = SSpawnAtPosition(_drone, map.GridCoords);
            var droneComponent = SEntMan.GetComponent<FpvDroneComponent>(droneUid);
            var containerSystem = Server.System<SharedContainerSystem>();

            Assert.That(containerSystem.TryGetContainer(droneUid, droneComponent.EmptiedContainerId, out var container),
                "the drone has no container by the name it empties");
            var payloadUid = SSpawnAtPosition(_payload, map.GridCoords);
            Assert.That(containerSystem.Insert(payloadUid, container), "precondition: the payload is loaded");

            var controlEvent = new SignalReceivedEvent(SEntMan.GetComponent<RemoteDroneComponent>(droneUid).SinkPort);
            SEntMan.EventBus.RaiseLocalEvent(droneUid, ref controlEvent);
            Assert.That(container.Contains(payloadUid), "a signal on the control port dropped the payload");

            var dropEvent = new SignalReceivedEvent(droneComponent.DropStoragePort);
            SEntMan.EventBus.RaiseLocalEvent(droneUid, ref dropEvent);
            Assert.That(container.Contains(payloadUid), Is.False, "a signal on the trigger port left the payload aboard");
            Assert.That(SEntMan.GetComponent<TransformComponent>(payloadUid).ParentUid, Is.EqualTo(map.Grid.Owner), "the payload did not land on the ground");
        });
    }
}
