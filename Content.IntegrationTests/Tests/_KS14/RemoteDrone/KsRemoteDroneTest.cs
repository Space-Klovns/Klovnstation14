#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.SurveillanceCamera;
using Content.Shared._KS14.FpvDrone;
using Content.Shared._KS14.RemoteDrone;
using Content.Shared.DeviceLinking;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.RemoteDrone;

/// <summary>
///     A remote drone, the controller linked to it, and the picture the drone's camera sends that controller while it is
///         flown.
/// </summary>
[TestFixture]
[TestOf(typeof(RemoteDroneSystem))]
[TestOf(typeof(SharedFpvDroneSystem))]
[TestOf(typeof(SurveillanceCameraMonitorSystem))]
public sealed class KsRemoteDroneTest : GameTest
{
    private readonly EntProtoId _dronePrototype = "KsTestRemoteDrone";
    private readonly EntProtoId _controllerPrototype = "KsTestRemoteDroneController";
    private readonly EntProtoId _pilotPrototype = "KsTestRemoteDronePilot";
    private readonly ProtoId<SourcePortPrototype> _sourcePort = "KsTestRemoteDroneSource";
    private readonly ProtoId<SinkPortPrototype> _sinkPort = "KsTestRemoteDroneSink";

    [TestPrototypes]
    private const string Prototypes = @"
- type: sourcePort
  id: KsTestRemoteDroneSource
  name: signal-port-name-remote-drone-sender
  description: signal-port-description-remote-drone-sender

- type: sinkPort
  id: KsTestRemoteDroneSink
  name: signal-port-name-remote-drone-receiver
  description: signal-port-description-remote-drone-receiver

- type: sinkPort
  id: KsTestRemoteDroneTrigger
  name: signal-port-name-fpv-drone-trigger
  description: signal-port-description-fpv-drone-trigger

- type: entity
  id: KsTestRemoteDroneCell
  components:
  - type: Item
  - type: PowerCell
  - type: Battery
    maxCharge: 100
    startingCharge: 100

- type: entity
  id: KsTestRemoteDrone
  components:
  - type: Physics
    bodyType: KinematicController
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.3
        density: 45
  - type: InputMover
  - type: PowerCellDraw
    drawRate: 0
    enabled: false
  - type: PowerCellSlot
    cellSlotId: cell_slot
  - type: ContainerContainer
    containers:
      cell_slot: !type:ContainerSlot
  - type: ItemSlots
    slots:
      cell_slot:
        name: power-cell-slot-component-slot-name-default
        startingItem: KsTestRemoteDroneCell
  - type: SurveillanceCamera
  - type: DeviceLinkSink
    ports:
    - KsTestRemoteDroneSink
    - KsTestRemoteDroneTrigger
  - type: RemoteDrone
    sinkPort: KsTestRemoteDroneSink
  - type: FpvDrone
    dropStoragePort: KsTestRemoteDroneTrigger

- type: entity
  id: KsTestRemoteDroneController
  components:
  - type: DeviceLinkSource
    ports:
    - KsTestRemoteDroneSource
  - type: RemoteDroneController
    sourcePort: KsTestRemoteDroneSource
  - type: SurveillanceCameraMonitor

- type: entity
  id: KsTestRemoteDronePilot
  components:
  - type: Physics
    bodyType: KinematicController
  - type: InputMover
";

    private SharedDeviceLinkSystem DeviceLink => SEntMan.System<SharedDeviceLinkSystem>();
    private RemoteDroneSystem Drones => SEntMan.System<RemoteDroneSystem>();

    private async Task<EntityUid> SpawnAsync(EntProtoId prototype)
    {
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() => uid = SEntMan.SpawnEntity(prototype, TestMap!.GridCoords));
        return uid;
    }

    private bool Link(EntityUid controllerUid, EntityUid droneUid)
    {
        return DeviceLink.ToggleLink(null, controllerUid, droneUid, _sourcePort, _sinkPort);
    }

    private async Task<(EntityUid Controller, EntityUid Drone, EntityUid Pilot)> SpawnLinkedAsync()
    {
        await Pair.CreateTestMap();
        var controllerUid = await SpawnAsync(_controllerPrototype);
        var droneUid = await SpawnAsync(_dronePrototype);
        var pilotUid = await SpawnAsync(_pilotPrototype);
        await Server.WaitAssertion(() =>
            Assert.That(Link(controllerUid, droneUid), Is.True, "precondition: the drone links to the controller"));
        return (controllerUid, droneUid, pilotUid);
    }

    private bool Fly(EntityUid controllerUid, EntityUid pilotUid)
    {
        return Drones.TryStartControlling((controllerUid, SEntMan.GetComponent<RemoteDroneControllerComponent>(controllerUid)), pilotUid);
    }

    private bool Land(EntityUid controllerUid)
    {
        return Drones.TryStopControlling((controllerUid, SEntMan.GetComponent<RemoteDroneControllerComponent>(controllerUid)));
    }

    /// <summary>
    ///     What <paramref name="controllerUid"/>'s monitor shows.
    /// </summary>
    private EntityUid? Picture(EntityUid controllerUid) => SEntMan.GetComponent<SurveillanceCameraMonitorComponent>(controllerUid).ActiveCamera;

    /// <summary>
    ///     A monitor drops a networked camera that has stopped answering its heartbeats. A drone's was put on the monitor
    ///         directly: it has no address to be asked at, so its silence means nothing, however long it lasts.
    /// </summary>
    [Test]
    public async Task PictureOutlastsTheHeartbeatTimeout()
    {
        var (controllerUid, droneUid, pilotUid) = await SpawnLinkedAsync();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Fly(controllerUid, pilotUid), Is.True, "precondition: the drone flies");
            Assert.That(Picture(controllerUid), Is.EqualTo(droneUid), "precondition: and its picture shows");

            // Longer than any timeout, without the wait. Only the monitor's system may write it.
            typeof(SurveillanceCameraMonitorComponent).GetProperty(nameof(SurveillanceCameraMonitorComponent.LastHeartbeat))!
                .SetValue(SEntMan.GetComponent<SurveillanceCameraMonitorComponent>(controllerUid), 100000f);
            Assert.That(SEntMan.GetComponent<SurveillanceCameraMonitorComponent>(controllerUid).LastHeartbeat,
                Is.GreaterThan(1000f), "precondition: no heartbeat for a long time");
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
            Assert.That(Picture(controllerUid), Is.EqualTo(droneUid), "the pilot lost the drone's picture to a heartbeat it can't answer"));
    }

    /// <summary>
    ///     A flight that ends takes its picture with it, by hand or by a flat cell, and the next flight brings it back.
    /// </summary>
    [Test]
    public async Task PictureEndsWithTheFlight([Values] bool flatCell)
    {
        var (controllerUid, droneUid, pilotUid) = await SpawnLinkedAsync();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Fly(controllerUid, pilotUid), Is.True, "precondition: the drone flies");
            Assert.That(Picture(controllerUid), Is.EqualTo(droneUid), "precondition: and its picture shows");

            if (flatCell)
                SetCharge(droneUid, 0f);
            else
                Land(controllerUid);

            Assert.That(SEntMan.GetComponent<RemoteDroneControllerComponent>(controllerUid).Controlling, Is.False,
                "precondition: the flight is over");
            Assert.That(Picture(controllerUid), Is.Null, "a drone that landed still sends its picture");

            if (flatCell)
                SetCharge(droneUid, 100f);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Fly(controllerUid, pilotUid), Is.True, "precondition: the drone flies again");
            Assert.That(Picture(controllerUid), Is.EqualTo(droneUid), "the second flight has no picture");
        });
    }

    private void SetCharge(EntityUid droneUid, float charge)
    {
        Assert.That(SEntMan.System<PowerCellSystem>().TryGetBatteryFromSlot(droneUid, out var battery), Is.True, "precondition: the drone has a cell");
        SEntMan.System<SharedBatterySystem>().SetCharge(battery!.Value.AsNullable(), charge);
    }
}
