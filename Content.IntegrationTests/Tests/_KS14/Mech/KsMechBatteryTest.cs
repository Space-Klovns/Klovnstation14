#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Alert;
using Content.Shared.FixedPoint;
using Content.Shared.Mech.Components;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Vehicle.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Mech;

/// <summary>
///     A mech's energy is its battery's charge, however that changes, and its pilot is shown the charge as an alert.
/// </summary>
public sealed class KsMechBatteryTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // has alerts

    private const string TestMech = "KsMechBatteryTestMech";
    private const string TestMechBattery = "KsMechBatteryTestMechBattery";
    private const string TestMechRechargingBattery = "KsMechBatteryTestMechRechargingBattery";
    private const string TestRechargingMech = "KsMechBatteryTestRechargingMech";

    private readonly EntProtoId _testMech = TestMech;
    private readonly ProtoId<AlertPrototype> _lowAlert = "KsMechBattery";
    private readonly ProtoId<AlertPrototype> _emptyAlert = "KsMechBatteryEmpty";
    private readonly ProtoId<AlertPrototype> _noneAlert = "KsMechBatteryNone";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {TestMechBattery}
  components:
  - type: Battery
    maxCharge: 1000
    startingCharge: 1000

- type: entity
  id: {TestMechRechargingBattery}
  components:
  - type: Battery
    maxCharge: 1000
    startingCharge: 0
  - type: BatterySelfRecharger
    autoRechargeRate: 500
    autoRechargePauseTime: 0

- type: entity
  parent: {TestMech}
  id: {TestRechargingMech}
  components:
  - type: ContainerFill
    containers:
      mech-battery-slot:
      - {TestMechRechargingBattery}

- type: entity
  id: {TestMech}
  components:
  - type: Physics
    bodyType: KinematicController
  - type: Appearance
  - type: InputMover
  - type: Mech
  - type: Vehicle
  - type: ContainerContainer
    containers:
      mech-pilot-slot: !type:ContainerSlot
  - type: ContainerVehicle
    containerId: mech-pilot-slot
  - type: ContainerFill
    containers:
      mech-battery-slot:
      - {TestMechBattery}
";

    private EntityUid _mech;
    private EntityUid _battery;

    private async Task Board()
    {
        await Server.WaitPost(() =>
        {
            _mech = SEntMan.SpawnEntity(_testMech, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            _battery = SEntMan.GetComponent<MechComponent>(_mech).BatterySlot.ContainedEntity!.Value;
            Assert.That(SEntMan.System<VehicleSystem>().TryEnter(_mech, SPlayer), "the player could not board the mech");
        });
        await RunTicks(2);
    }

    private async Task SetBatteryFraction(float fraction)
    {
        await Server.WaitPost(() =>
        {
            var battery = SEntMan.GetComponent<BatteryComponent>(_battery);
            SEntMan.System<SharedBatterySystem>().SetCharge((_battery, battery), battery.MaxCharge * fraction);
        });
        await RunTicks(2);
    }

    private (bool Shown, short? Severity) GetAlert(ProtoId<AlertPrototype> alert)
    {
        var alerts = SEntMan.System<AlertsSystem>();
        var state = default(AlertState);
        var shown = alerts.TryGet(alert, out var proto) && alerts.TryGetAlertState(SPlayer, proto.AlertKey, out state) && state.Type == alert;
        return (shown, shown ? state.Severity : null);
    }

    [Test]
    public async Task ExternallyChargedBatteryUpdatesMechEnergy()
    {
        await Board();

        await SetBatteryFraction(0.3f);

        await Server.WaitAssertion(() =>
        {
            var mechComponent = SEntMan.GetComponent<MechComponent>(_mech);
            var batteryComponent = SEntMan.GetComponent<BatteryComponent>(_battery);
            Assert.That((float)mechComponent.Energy, Is.EqualTo(SEntMan.System<SharedBatterySystem>().GetCharge((_battery, batteryComponent))).Within(0.02f),
                "the mech's energy did not follow its battery being drained from outside");
        });

        await SetBatteryFraction(1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<MechComponent>(_mech).Energy, Is.EqualTo(FixedPoint2.New(1000)),
                "the mech's energy did not follow its battery being charged from outside");
        });
    }

    /// <summary>
    ///     A self-recharging cell refills with no event: the mech has to notice without anyone touching the charge.
    /// </summary>
    [Test]
    public async Task SelfRechargingBatteryRevivesAnEmptyMech()
    {
        await Server.WaitPost(() =>
        {
            _mech = SEntMan.SpawnEntity(TestRechargingMech, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            Assert.That(SEntMan.System<VehicleSystem>().TryEnter(_mech, SPlayer), "the player could not board the mech");
        });

        // The mech's own energy copy is the thing under test: wait on it, with a generous cap.
        await RunTicks(2);
        await Server.WaitAssertion(() => Assert.That(GetAlert(_emptyAlert).Shown, Is.True, "the empty cell showed no empty alert"));

        await RunSeconds(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<MechComponent>(_mech).Energy, Is.GreaterThan(FixedPoint2.Zero),
                "the mech's energy stayed at zero while its cell recharged");
            Assert.That(GetAlert(_emptyAlert).Shown, Is.False, "the empty alert stayed while the cell recharged");
        });
    }

    [Test]
    public async Task PilotSeesBatteryAlertWithSeverity()
    {
        await Board();

        await Server.WaitAssertion(() =>
        {
            Assert.That(GetAlert(_lowAlert).Shown, Is.False, "a full mech battery showed a low charge alert");
        });

        foreach (var (fraction, expected) in new[] { (0.6f, (short)1), (0.4f, (short)2), (0.1f, (short)3) })
        {
            await SetBatteryFraction(fraction);
            await Server.WaitAssertion(() =>
            {
                var (shown, severity) = GetAlert(_lowAlert);
                Assert.That(shown, Is.True, $"no low charge alert at {fraction}");
                Assert.That(severity, Is.EqualTo(expected), $"wrong alert severity at {fraction}");
            });
        }

        await SetBatteryFraction(0f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetAlert(_emptyAlert).Shown, Is.True, "no empty alert at zero charge");
            Assert.That(GetAlert(_lowAlert).Shown, Is.False, "the low alert stayed beside the empty one");
        });

        await SetBatteryFraction(1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetAlert(_emptyAlert).Shown, Is.False, "the empty alert stayed after charging");
        });

        await Server.WaitPost(() => SEntMan.System<Content.Server.Mech.Systems.MechSystem>().RemoveBattery(_mech));
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetAlert(_noneAlert).Shown, Is.True, "no missing battery alert");
        });

        await Server.WaitPost(() => SEntMan.System<VehicleSystem>().TryExit(_mech));
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetAlert(_noneAlert).Shown, Is.False, "the alert stayed after leaving the mech");
        });
    }
}
