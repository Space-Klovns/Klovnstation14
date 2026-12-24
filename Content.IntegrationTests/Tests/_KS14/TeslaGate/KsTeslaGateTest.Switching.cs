#nullable enable
using System.IO;
using System.Linq;
using Content.Server._KS14.TeslaGate;
using Content.Server.AlertLevel;
using Content.Server.Wires;
using Content.Shared._KS14.TeslaGate;
using Content.Shared.Power.EntitySystems;
using NUnit.Framework;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.TeslaGate;

/// <summary>
///     What switches a gate on and off besides its shock cycle: its wires, its power and an alert.
/// </summary>
public sealed partial class KsTeslaGateTest
{
    private readonly EntProtoId _wiredGate = "KsTestWiredGate";

    [TestPrototypes]
    private const string WiredGatePrototypes = @"
- type: wireLayout
  id: KsTestWiredGate
  wires:
  - !type:TeslaGateSafetyWireAction
    timeout: 2
  - !type:TeslaGateForceWireAction
  - !type:TeslaGateAuxWireAction

- type: entity
  parent: KsTestGate
  id: KsTestWiredGate
  components:
  - type: UserInterface
  - type: Wires
    layoutId: KsTestWiredGate
";

    private (Wire Wire, TAction Action) GetWire<TAction>(EntityUid gate) where TAction : IWireAction
    {
        var wire = SComp<WiresComponent>(gate).WiresList.Single(wire => wire.Action is TAction);
        return (wire, (TAction) wire.Action!);
    }

    /// <summary>
    ///     A pulsed safety wire speeds the gate up for a while only: it then goes on at its own interval.
    /// </summary>
    [Test]
    public async Task PulsedSafetyWireWearsOff()
    {
        var grid = await BuildFloor(4);
        EntityUid gate = default;
        await Server.WaitPost(() => gate = SpawnAt(_wiredGate, grid, 1.5f));
        var gateComponent = SComp<TeslaGateComponent>(gate);
        var ownInterval = gateComponent.PulseInterval;

        await Server.WaitPost(() =>
        {
            var (wire, action) = GetWire<TeslaGateSafetyWireAction>(gate);
            action.Pulse(gate, wire);
        });
        Assert.That(gateComponent.IsIntervalHacked, "precondition: the pulse hacked the interval");
        Assert.That(await RunUntil(() => !gateComponent.IsIntervalHacked, TimeSpan.FromSeconds(10)), "the pulse never wore off");

        // The first shock was scheduled with the hacked interval, so the gap is taken after it.
        var shockTimes = new TimeSpan[2];
        for (var i = 0; i < shockTimes.Length; i++)
        {
            Assert.That(await RunUntil(() => !gateComponent.CurrentlyShocking, ownInterval * 10));
            Assert.That(await RunUntil(() => gateComponent.CurrentlyShocking, ownInterval * 10), "the gate stopped shocking for good");
            shockTimes[i] = gateComponent.LastShockTime;
        }

        Assert.That(shockTimes[1] - shockTimes[0], Is.EqualTo(ownInterval).Within(TimeSpan.FromSeconds(0.1)),
            "the gate didn't go back to its own interval");
    }

    public enum SwitchOff
    {
        AlertLevel,
        ForceWire,
        AuxWire,
    }

    /// <summary>
    ///     Switched off while it has no power, the gate stays off when the power is back.
    /// </summary>
    [Test]
    public async Task GateSwitchedOffWithoutPowerStaysOff([Values] SwitchOff switchOff)
    {
        var grid = await BuildFloor(4);
        EntityUid gate = default;
        await Server.WaitPost(() => gate = SpawnAt(_wiredGate, grid, 1.5f));
        var gateComponent = SComp<TeslaGateComponent>(gate);
        var powerSystem = SEntMan.System<SharedPowerReceiverSystem>();
        Assert.That(await RunUntil(() => gateComponent.Enabled && powerSystem.IsPowered(gate), TimeSpan.FromSeconds(2)),
            "precondition: the gate starts enabled and powered");

        await Server.WaitPost(() =>
        {
            gateComponent.IsForceHacked = switchOff != SwitchOff.AlertLevel;
            powerSystem.SetNeedsPower(gate, true);
        });
        Assert.That(await RunUntil(() => !gateComponent.Enabled, TimeSpan.FromSeconds(2)), "precondition: no power switches it off");

        await Server.WaitPost(() => SwitchGateOff(gate, switchOff));
        await Server.WaitPost(() => powerSystem.SetNeedsPower(gate, false));
        Assert.That(await RunUntil(() => powerSystem.IsPowered(gate), TimeSpan.FromSeconds(2)), "precondition: the power is back");
        await Pair.RunTicksSync(2);

        Assert.That(gateComponent.Enabled, Is.False, $"the gate forgot the {switchOff} that switched it off");
    }

    private void SwitchGateOff(EntityUid gate, SwitchOff switchOff)
    {
        switch (switchOff)
        {
            case SwitchOff.AlertLevel:
                var station = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
                SEntMan.AddComponent<AlertLevelComponent>(station);
                SEntMan.EventBus.RaiseEvent(EventSource.Local, new AlertLevelChangedEvent(station, "green"));
                break;
            case SwitchOff.ForceWire:
                var (forceWire, forceAction) = GetWire<TeslaGateForceWireAction>(gate);
                forceAction.Pulse(gate, forceWire);
                break;
            case SwitchOff.AuxWire:
                var (auxWire, auxAction) = GetWire<TeslaGateAuxWireAction>(gate);
                auxAction.Cut(gate, auxWire);
                break;
        }
    }

    [Test]
    public async Task SwitchedOffGateCanBeSaved()
    {
        var grid = await BuildFloor(4);
        await Server.WaitAssertion(() =>
        {
            var gate = SpawnAt(_gate, grid, 1.5f);
            SEntMan.System<SharedTeslaGateSystem>().Disable((gate, SComp<TeslaGateComponent>(gate)));

            var writer = new StringWriter();
            Assert.That(SEntMan.System<MapLoaderSystem>().TrySaveGrid(grid.Owner, writer), Is.True);
            Assert.That(writer.ToString(), Does.Contain($"proto: {_gate.Id}"));
        });
    }
}
