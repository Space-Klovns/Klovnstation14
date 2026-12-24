#nullable enable
using System.Linq;
using Content.Server._KS14.TeslaGate;
using Content.Server.Wires;
using Content.Shared._KS14.TeslaGate;
using NUnit.Framework;
using Robust.Shared.GameObjects;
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
}
