using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.Monitor.Systems;
using Content.Server.DeviceNetwork;
using Content.Server.Power.Components;
using Content.Shared.Atmos.Monitor;
using Content.Shared.Atmos.Monitor.Components;
using Content.Shared.DeviceNetwork;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.DeviceNetwork.Events;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Throttles;

/// <summary>
///     Behaviour that depends on how often a system runs: what a shorter interval must not change, and what it is for.
/// </summary>
[TestFixture]
public sealed class KsThrottleIntervalTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsThrottleTestWell
  components:
  - type: GravityWell
    maxRange: 20
    baseRadialAcceleration: 10

- type: entity
  id: KsThrottleTestBody
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      body:
        shape:
          !type:PhysShapeCircle
          radius: 0.1
        density: 100

- type: entity
  id: KsThrottleTestHorizon
  components:
  - type: Physics
    bodyType: Static
  - type: EventHorizon
    radius: 2
    consumeTiles: false

- type: entity
  id: KsThrottleTestMorsel
";

    private readonly EntProtoId _wellId = "KsThrottleTestWell";
    private readonly EntProtoId _bodyId = "KsThrottleTestBody";
    private readonly EntProtoId _horizonId = "KsThrottleTestHorizon";
    private readonly EntProtoId _morselId = "KsThrottleTestMorsel";
    private static readonly EntProtoId FirelockId = "Firelock";
    private static readonly EntProtoId AirAlarmId = "AirAlarm";

    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    /// <summary>
    ///     A well with acceleration <c>a</c> gives a body <c>d</c> metres away <c>a / d</c> of speed per second,
    ///     however often it pulses.
    /// </summary>
    [Test]
    public async Task GravityWellStrengthPerSecond()
    {
        const float distance = 10f;
        const int ticks = 150;

        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var entMan = server.EntMan;
        var physics = entMan.System<SharedPhysicsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        EntityUid bodyUid = default;

        await server.WaitPost(() =>
        {
            var origin = testMap.MapCoords;
            bodyUid = entMan.SpawnEntity(_bodyId, origin.Offset(new Vector2(distance, 0f)));
            physics.SetBodyStatus(bodyUid, entMan.GetComponent<PhysicsComponent>(bodyUid), BodyStatus.InAir);
            entMan.SpawnEntity(_wellId, origin);
        });

        var total = 0f;
        for (var i = 0; i < ticks; i++)
        {
            await Pair.RunTicksSync(1);
            await server.WaitPost(() =>
            {
                total += entMan.GetComponent<PhysicsComponent>(bodyUid).LinearVelocity.Length();
                physics.SetLinearVelocity(bodyUid, Vector2.Zero);
            });
        }

        var expected = 10f / distance * ticks * (float)timing.TickPeriod.TotalSeconds;
        Assert.That(total, Is.EqualTo(expected).Within(expected * 0.08f));
    }

    /// <summary>
    ///     Something that appears inside an event horizon without colliding with it is gone almost at once.
    /// </summary>
    [Test]
    public async Task EventHorizonDoesNotLetThingsSit()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var entMan = server.EntMan;
        var timing = server.ResolveDependency<IGameTiming>();
        EntityUid morselUid = default;

        await server.WaitPost(() => entMan.SpawnEntity(_horizonId, testMap.MapCoords));
        await Pair.RunTicksSync(20);
        await server.WaitPost(() => morselUid = entMan.SpawnEntity(_morselId, testMap.MapCoords));
        // A fifth of a second.
        await Pair.RunTicksSync(timing.TickRate / 5);

        await server.WaitAssertion(() => Assert.That(entMan.EntityExists(morselUid), Is.False));
    }

    /// <summary>
    ///     A firelock opened during an atmos alarm shuts again within a third of a second, and a row of them does not
    ///     all do so on one tick.
    /// </summary>
    [Test]
    public async Task FirelocksCloseSoonAndNotInLockstep()
    {
        const int count = 24;

        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var entMan = server.EntMan;
        var doorSystem = entMan.System<SharedDoorSystem>();
        var alarmable = entMan.System<AtmosAlarmableSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var firelocks = new List<EntityUid>();

        await server.WaitPost(() =>
        {
            for (var i = 0; i < count; i++)
            {
                var uid = entMan.SpawnEntity(FirelockId, testMap.MapCoords.Offset(new Vector2(i * 2f, 0f)));
                entMan.GetComponent<ApcPowerReceiverComponent>(uid).NeedsPower = false;
                firelocks.Add(uid);
            }
        });
        await Pair.RunTicksSync(5);
        await server.WaitPost(() => firelocks.ForEach(uid => alarmable.ForceAlert(uid, AtmosAlarmType.Danger)));
        await Pair.RunTicksSync(120);

        await server.WaitAssertion(() =>
        {
            foreach (var uid in firelocks)
            {
                Assert.That(entMan.GetComponent<DoorComponent>(uid).State, Is.EqualTo(DoorState.Closed));
                doorSystem.StartOpening(uid);
            }
        });

        var opened = new Dictionary<EntityUid, int>();
        var delays = new Dictionary<EntityUid, int>();
        for (var tick = 0; tick < 200 && delays.Count < count; tick++)
        {
            await Pair.RunTicksSync(1);
            await server.WaitPost(() =>
            {
                foreach (var uid in firelocks)
                {
                    var state = entMan.GetComponent<DoorComponent>(uid).State;
                    if (state == DoorState.Opening)
                        continue;

                    // A door can finish opening and be shut again within one tick.
                    opened.TryAdd(uid, tick);
                    if (state is DoorState.Closing or DoorState.Closed)
                        delays.TryAdd(uid, tick - opened[uid]);
                }
            });
        }

        Assert.That(delays, Has.Count.EqualTo(count), "Not every firelock shut again.");
        Assert.That(delays.Values.Max(), Is.LessThanOrEqualTo(timing.TickRate / 3));
        Assert.That(delays.Values.Distinct().Count(), Is.GreaterThan(1), "Every firelock was checked on the same tick.");
    }

    /// <summary>
    ///     A sensor's reply reaches the air alarm's window state within a couple of ticks.
    /// </summary>
    [Test]
    public async Task AirAlarmSensorReplyReachesWindow()
    {
        const string address = "ks-test-sensor";

        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var entMan = server.EntMan;
        var userInterface = entMan.System<UserInterfaceSystem>();
        EntityUid alarmUid = default;

        await server.WaitPost(() => alarmUid = entMan.SpawnEntity(AirAlarmId, testMap.MapCoords));
        await Pair.RunTicksSync(5);
        await server.WaitPost(() =>
        {
            var payload = new NetworkPayload
            {
                [DeviceNetworkConstants.Command] = AtmosDeviceNetworkSystem.SyncData,
                [AtmosDeviceNetworkSystem.SyncData] = new AtmosSensorData(101f, 293f, 1f, AtmosAlarmType.Normal, new(), new(), new(), new()),
            };
            var device = entMan.GetComponent<DeviceNetworkComponent>(alarmUid);
            var packet = new DeviceNetworkPacketEvent(device.DeviceNetId, device.Address, 0, address, alarmUid, payload);
            entMan.EventBus.RaiseLocalEvent(alarmUid, packet);
        });
        await Pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(userInterface.TryGetUiState<AirAlarmUIState>(alarmUid, SharedAirAlarmInterfaceKey.Key, out var state));
            Assert.That(state!.DeviceData.Select(device => device.Item1), Does.Contain(address));
        });
    }
}
