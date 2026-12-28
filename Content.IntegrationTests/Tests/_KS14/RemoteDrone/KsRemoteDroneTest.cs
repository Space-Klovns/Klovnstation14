#nullable enable
using System.IO;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.SurveillanceCamera;
using Content.Shared._KS14.FpvDrone;
using Content.Shared._KS14.RemoteDrone;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DeviceLinking;
using Content.Shared.Movement.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Content.Shared.PowerCell.Components;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.Weapons.Ranged.Components;
using NUnit.Framework;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Components;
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
    private readonly EntProtoId _flybyDronePrototype = "KsTestRemoteDroneWithFlyby";
    private readonly EntProtoId _controllerPrototype = "KsTestRemoteDroneController";
    private readonly EntProtoId _pilotPrototype = "KsTestRemoteDronePilot";
    private readonly ProtoId<SourcePortPrototype> _sourcePort = "KsTestRemoteDroneSource";
    private readonly ProtoId<SinkPortPrototype> _sinkPort = "KsTestRemoteDroneSink";
    private readonly ProtoId<SinkPortPrototype> _triggerPort = "KsTestRemoteDroneTrigger";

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
  parent: KsTestRemoteDrone
  id: KsTestRemoteDroneWithFlyby
  components:
  - type: Appearance
  - type: FlyBySound
    prob: 0
  - type: FpvDrone
    dropStoragePort: KsTestRemoteDroneTrigger
    flybySoundProbability: 0.5
    audioSpecifier:
      path: /Audio/Effects/adminhelp.ogg
      params:
        loop: true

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
  parent: KsTestRemoteDroneController
  id: KsTestEarlyRemoteDroneController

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

    private async Task<(EntityUid Controller, EntityUid Drone, EntityUid Pilot)> SpawnLinkedAsync(EntProtoId? drone = null)
    {
        await Pair.CreateTestMap();
        var controllerUid = await SpawnAsync(_controllerPrototype);
        var droneUid = await SpawnAsync(drone ?? _dronePrototype);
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

    /// <summary>
    ///     A drone answers to one controller: the last linked. The one before it is unlinked as if by hand, in the middle
    ///         of a flight or not, and going away later costs the new one nothing.
    /// </summary>
    [Test]
    public async Task NewestControllerTakesTheDrone([Values] bool inFlight)
    {
        var (oldUid, droneUid, pilotUid) = await SpawnLinkedAsync();
        var newUid = await SpawnAsync(_controllerPrototype);
        await Server.WaitAssertion(() =>
        {
            if (inFlight)
                Assert.That(Fly(oldUid, pilotUid), Is.True, "precondition: the drone flies");

            Assert.That(Link(newUid, droneUid), Is.True, "precondition: the drone links to a second controller");

            var oldComponent = SEntMan.GetComponent<RemoteDroneControllerComponent>(oldUid);
            Assert.Multiple(() =>
            {
                Assert.That(oldComponent.LinkedDroneUid, Is.Null, "the old controller still names a drone that is another's");
                Assert.That(DeviceLink.GetLinkedSinks(oldUid, _sourcePort), Is.Empty, "the old controller's device link is still there");
                Assert.That(oldComponent.Controlling, Is.False, "the old controller still flies the drone");
                Assert.That(Picture(oldUid), Is.Null, "the old controller still gets the drone's picture");
            });
            AssertLinked(newUid, droneUid);
        });

        await Server.WaitPost(() => SEntMan.DeleteEntity(oldUid));
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            AssertLinked(newUid, droneUid);
            Assert.That(Fly(newUid, pilotUid), Is.True, "the new controller flies the drone");
            Assert.That(Picture(newUid), Is.EqualTo(droneUid), "and gets its picture");
        });
    }

    /// <summary>
    ///     A controller has one drone: linked to another, it leaves its first with no controller.
    /// </summary>
    [Test]
    public async Task ControllerLeavesItsOldDrone()
    {
        var (controllerUid, oldDroneUid, _) = await SpawnLinkedAsync();
        var newDroneUid = await SpawnAsync(_dronePrototype);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Link(controllerUid, newDroneUid), Is.True, "precondition: the controller links to a second drone");
            Assert.That(SEntMan.GetComponent<RemoteDroneComponent>(oldDroneUid).LinkedControllerUid, Is.Null,
                "the old drone still names a controller that has another");
            AssertLinked(controllerUid, newDroneUid);
        });
    }

    /// <summary>
    ///     A controller's port goes only to a drone's own control port. Refused at any other, it stays linked as it was.
    /// </summary>
    [Test]
    public async Task ControllerIsRefusedAtTheDronesOtherPorts()
    {
        var (controllerUid, droneUid, pilotUid) = await SpawnLinkedAsync();
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeviceLink.ToggleLink(null, controllerUid, droneUid, _sourcePort, _triggerPort), Is.False,
                "the drone's trigger port took its controller's link");
            AssertLinked(controllerUid, droneUid);
            Assert.That(Fly(controllerUid, pilotUid), Is.True, "the drone still flies");
            Assert.That(Picture(controllerUid), Is.EqualTo(droneUid), "and still sends its picture");
        });
    }

    /// <summary>
    ///     A refused link leaves nothing behind on a controller that had none.
    /// </summary>
    [Test]
    public async Task RefusedLinkIsNotRemembered()
    {
        await Pair.CreateTestMap();
        var controllerUid = await SpawnAsync(_controllerPrototype);
        var droneUid = await SpawnAsync(_dronePrototype);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeviceLink.ToggleLink(null, controllerUid, droneUid, _sourcePort, _triggerPort), Is.False, "precondition: refused");
            AssertNothingRemembered();

            // As a device list or a network configurator links.
            DeviceLink.SaveLinks(null, controllerUid, droneUid, [(_sourcePort, _triggerPort)]);
            AssertNothingRemembered();

            void AssertNothingRemembered()
            {
                Assert.That(SEntMan.GetComponent<DeviceLinkSourceComponent>(controllerUid).LinkedPorts, Is.Empty);
                Assert.That(SEntMan.GetComponent<DeviceLinkSinkComponent>(droneUid).LinkedSources, Is.Empty, "the drone lists a controller it refused");
            }
        });
    }

    /// <summary>
    ///     A pilot who leaves their body in flight stops being sent the drone's surroundings, and is sent them again once
    ///         back, as the body still has the monitor open. The flight ending without them is no error.
    /// </summary>
    [Test]
    public async Task PilotMayLeaveMidFlight()
    {
        var (controllerUid, droneUid, pilotUid) = await SpawnLinkedAsync();
        await Server.WaitAssertion(() =>
        {
            Server.PlayerMan.SetAttachedEntity(ServerSession!, pilotUid);
            SEntMan.System<SurveillanceCameraMonitorSystem>().AfterOpenUserInterface(controllerUid, pilotUid);
            Assert.That(Fly(controllerUid, pilotUid), Is.True, "precondition: the drone flies");
            Assert.That(SEntMan.GetComponent<SurveillanceCameraComponent>(droneUid).ActivePvsViewers, Does.Contain(pilotUid), "precondition: watched");

            Assert.That(ServerSession!.ViewSubscriptions, Does.Contain(droneUid), "precondition: and sent its surroundings");

            var otherBodyUid = SEntMan.SpawnEntity(_pilotPrototype, TestMap!.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, otherBodyUid);
            Assert.That(ServerSession!.ViewSubscriptions, Does.Not.Contain(droneUid), "the pilot is still sent the drone's surroundings");

            Server.PlayerMan.SetAttachedEntity(ServerSession!, pilotUid);
            Assert.That(ServerSession!.ViewSubscriptions, Does.Contain(droneUid), "the pilot came back to a monitor with no picture");

            Server.PlayerMan.SetAttachedEntity(ServerSession!, otherBodyUid);
            Land(controllerUid);
            Assert.That(SEntMan.GetComponent<SurveillanceCameraComponent>(droneUid).ActivePvsViewers, Is.Empty, "the camera still counts them as watching");
        });
    }

    /// <summary>
    ///     A saved map keeps only the device link. A loaded pair is linked by it right away, and can be unlinked and
    ///         linked again.
    /// </summary>
    [TestCase("KsTestRemoteDroneController", Description = "loaded after its drone")]
    [TestCase("KsTestEarlyRemoteDroneController", Description = "loaded before its drone, as maps are sorted by prototype")]
    public async Task LoadedPairIsLinked(string controllerPrototype)
    {
        await Pair.CreateTestMap();
        var savedControllerUid = await SpawnAsync(controllerPrototype);
        var savedDroneUid = await SpawnAsync(_dronePrototype);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Link(savedControllerUid, savedDroneUid), Is.True, "precondition: linked");

            var mapLoaderSystem = SEntMan.System<MapLoaderSystem>();
            using var writer = new StringWriter();
            Assert.That(mapLoaderSystem.TrySaveGrid(TestMap!.Grid.Owner, writer), Is.True, "precondition: the grid saves");

            using var reader = new StringReader(writer.ToString());
            var options = DeserializationOptions.Default with { InitializeMaps = true };
            Assert.That(mapLoaderSystem.TryLoadGrid(reader, "ks-drone-save-test", out _, out var grid, options), Is.True, "precondition: the grid loads");

            var controllerUid = LoadedOnto<RemoteDroneControllerComponent>(grid!.Value.Owner);
            var droneUid = LoadedOnto<RemoteDroneComponent>(grid.Value.Owner);
            AssertLinked(controllerUid, droneUid);
            var pilotUid = SEntMan.SpawnEntity(_pilotPrototype, TestMap!.GridCoords);
            Assert.That(Fly(controllerUid, pilotUid), Is.True, "the loaded drone doesn't fly");
            Land(controllerUid);

            Link(controllerUid, droneUid);
            Assert.That(SEntMan.GetComponent<RemoteDroneControllerComponent>(controllerUid).LinkedDroneUid, Is.Null, "one click unlinks a linked pair");
            Assert.That(Link(controllerUid, droneUid), Is.True, "the loaded drone doesn't link");
            AssertLinked(controllerUid, droneUid);
        });
    }

    /// <summary>
    ///     A controller saved while <see cref="FpvDroneControllerComponent"/> still was has one before it is linked.
    /// </summary>
    [Test]
    public async Task ControllerWithAnOldSavesComponentCanBeLinked()
    {
        await Pair.CreateTestMap();
        var controllerUid = await SpawnAsync(_controllerPrototype);
        var droneUid = await SpawnAsync(_dronePrototype);
        await Server.WaitAssertion(() =>
        {
            SEntMan.AddComponent<FpvDroneControllerComponent>(controllerUid);
            Assert.That(Link(controllerUid, droneUid), Is.True, "the drone doesn't link");
            Assert.That(SEntMan.GetComponent<FpvDroneControllerComponent>(controllerUid).HasSufficientCharge, Is.True, "the drone's charge isn't known");
        });
    }

    private EntityUid LoadedOnto<TComp>(EntityUid gridUid) where TComp : IComponent
    {
        var query = SEntMan.AllEntityQueryEnumerator<TComp, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == gridUid)
                return uid;
        }

        Assert.Fail($"No {typeof(TComp).Name} was loaded.");
        return default;
    }

    /// <summary>
    ///     The client hears that a drone was unlinked: it predicts from it who may pick the drone up, and what examining
    ///         it says.
    /// </summary>
    [Test]
    public async Task ClientHearsOfTheUnlink()
    {
        var (controllerUid, droneUid, _) = await SpawnLinkedAsync();
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() => Assert.That(ClientDrone(droneUid).LinkedControllerUid,
            Is.EqualTo(Pair.ToClientUid(controllerUid)), "precondition: the client knows of the link"));

        await Server.WaitPost(() => DeviceLink.RemoveSinkFromSource(controllerUid, droneUid));
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<RemoteDroneComponent>(droneUid).LinkedControllerUid,
            Is.Null, "precondition: unlinked on the server"));
        await Client.WaitAssertion(() => Assert.That(ClientDrone(droneUid).LinkedControllerUid, Is.Null,
            "the client still thinks the drone is linked"));
    }

    /// <summary>
    ///     Everything a flight switches on is off before it, on during it, and off again after it.
    /// </summary>
    [Test]
    public async Task FlightSwitchesTheDroneOnAndOff()
    {
        var (controllerUid, droneUid, pilotUid) = await SpawnLinkedAsync(_flybyDronePrototype);
        await Server.WaitAssertion(() =>
        {
            AssertFlying(droneUid, pilotUid, flying: false, "before the flight");
            Assert.That(Fly(controllerUid, pilotUid), Is.True, "precondition: the drone flies");
            AssertFlying(droneUid, pilotUid, flying: true, "in flight");
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            AssertFlying(droneUid, pilotUid, flying: true, "a while into the flight");
            Assert.That(Land(controllerUid), Is.True, "precondition: the drone lands");
        });
        await Pair.RunTicksSync(5); // its relay and sound go at the end of the tick

        await Server.WaitAssertion(() => AssertFlying(droneUid, pilotUid, flying: false, "after the flight"));
    }

    private void AssertFlying(EntityUid droneUid, EntityUid pilotUid, bool flying, string when)
    {
        var droneComponent = SEntMan.GetComponent<FpvDroneComponent>(droneUid);
        var cellSlotId = SEntMan.GetComponent<PowerCellSlotComponent>(droneUid).CellSlotId;
        SEntMan.System<SharedAppearanceSystem>().TryGetData<bool>(droneUid, FpvDroneVisuals.Active, out var visiblyActive);
        SEntMan.System<ItemSlotsSystem>().TryGetSlot(droneUid, cellSlotId, out var cellSlot);

        Assert.Multiple(() =>
        {
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(droneUid).BodyStatus,
                Is.EqualTo(flying ? BodyStatus.InAir : BodyStatus.OnGround), $"{when}: in the air");
            Assert.That(SEntMan.GetComponent<FlyBySoundComponent>(droneUid).Prob,
                Is.EqualTo(flying ? droneComponent.FlybySoundProbability : 0f), $"{when}: flyby sound chance");
            Assert.That(SEntMan.GetComponent<PowerCellDrawComponent>(droneUid).Enabled, Is.EqualTo(flying), $"{when}: draws from its cell");
            Assert.That(cellSlot?.Locked, Is.EqualTo(flying), $"{when}: cell locked in");
            Assert.That(visiblyActive, Is.EqualTo(flying), $"{when}: shown active");
            Assert.That(droneComponent.AudioUid != null, Is.EqualTo(flying), $"{when}: flying sound");
            Assert.That(SEntMan.HasComponent<RelayInputMoverComponent>(pilotUid), Is.EqualTo(flying), $"{when}: pilot steers it");
            Assert.That(SEntMan.HasComponent<MovementRelayTargetComponent>(droneUid), Is.EqualTo(flying), $"{when}: takes the pilot's steering");
        });
    }

    private RemoteDroneComponent ClientDrone(EntityUid droneUid) => CEntMan.GetComponent<RemoteDroneComponent>(Pair.ToClientUid(droneUid));

    /// <summary>
    ///     Both ends name each other, and the device link between them is there.
    /// </summary>
    private void AssertLinked(EntityUid controllerUid, EntityUid droneUid)
    {
        Assert.Multiple(() =>
        {
            Assert.That(SEntMan.GetComponent<RemoteDroneControllerComponent>(controllerUid).LinkedDroneUid, Is.EqualTo(droneUid),
                "the controller doesn't name its drone");
            Assert.That(SEntMan.GetComponent<RemoteDroneComponent>(droneUid).LinkedControllerUid, Is.EqualTo(controllerUid),
                "the drone doesn't name its controller");
            Assert.That(DeviceLink.GetLinkedSinks(controllerUid, _sourcePort), Is.EquivalentTo(new[] { droneUid }),
                "the device link between them is gone");
        });
    }

    private void SetCharge(EntityUid droneUid, float charge)
    {
        Assert.That(SEntMan.System<PowerCellSystem>().TryGetBatteryFromSlot(droneUid, out var battery), Is.True, "precondition: the drone has a cell");
        SEntMan.System<SharedBatterySystem>().SetCharge(battery!.Value.AsNullable(), charge);
    }
}
