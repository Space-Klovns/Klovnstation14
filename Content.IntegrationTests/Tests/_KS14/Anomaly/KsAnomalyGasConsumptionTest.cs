#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Helpers;
using Content.Server.Anomaly;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Anomaly.Components;
using Content.Shared._KS14.Anomaly.Prototypes;
using Content.Shared.Anomaly;
using Content.Shared.Anomaly.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Anomaly;

/// <summary>
///     An anomaly is changed by the two gases there is most of around it, nitrogen aside, in proportion to their partial
///         pressures, and uses them up.
/// </summary>
[TestOf(typeof(AnomalyGasConsumerComponent))]
public sealed class KsAnomalyGasConsumptionTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    // Gases no live effect is defined for, as an effect is found by its gas.
    private const Gas PrimaryGas = Gas.Evaporin;
    private const Gas SecondaryGas = Gas.WaterVapor;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: anomalyGasEffect
  id: KsTestAnomalyPrimaryEffect
  gas: {nameof(Gas.Evaporin)}
  stabilityModifier: 0.02
  severityModifier: 0.04
  healthModifier: -0.1
  pointMultiplier: 2
  pulseFrequencyMultiplier: 0.5
  decayBuffer: 0.4
  pulsePowerMultiplier: 3

- type: anomalyGasEffect
  id: KsTestAnomalySecondaryEffect
  gas: {nameof(Gas.WaterVapor)}
  stabilityModifier: -0.08
  severityModifier: 0.02
  healthModifier: -0.04
  pointMultiplier: 1.4
  pulseFrequencyMultiplier: 2
  decayBuffer: 0.8
  pulsePowerMultiplier: 0.6

- type: entity
  id: KsTestGasConsumingAnomaly
  components:
  - type: Anomaly
    pulseVariation: 0
    corePrototype: null
    coreInertPrototype: null
  - type: AnomalyGasConsumer
    minPressureThreshold: 10
    maxPressureCap: 110
    consumptionRate: 2
    secondaryGasPenalty: 0.5

- type: entity
  parent: KsTestGasConsumingAnomaly
  id: KsTestGasConsumingAnomalyQuick
  components:
  - type: Anomaly
    minPulseLength: 12
    maxPulseLength: 12.5
";

    private readonly EntProtoId _anomalyPrototype = "KsTestGasConsumingAnomaly";
    private readonly EntProtoId _quickAnomalyPrototype = "KsTestGasConsumingAnomalyQuick";
    private static readonly EntProtoId ScannerPrototype = "AnomalyScanner";
    private readonly ProtoId<AnomalyGasEffectPrototype> _primaryEffect = "KsTestAnomalyPrimaryEffect";
    private readonly ProtoId<AnomalyGasEffectPrototype> _secondaryEffect = "KsTestAnomalySecondaryEffect";
    private static readonly EntProtoId WallPrototype = "WallSolid";

    private EntityUid _gridUid;
    private EntityUid _anomalyUid;

    /// <summary>
    ///     An anomaly in a cell of its own, so nothing but it changes the cell's air.
    /// </summary>
    private async Task SetUpAnomaly(EntProtoId? prototype = null)
    {
        var testMap = await Pair.CreateTestMap();
        _gridUid = testMap.Grid.Owner;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    var tile = new Vector2i(x, y);
                    mapSystem.SetTile(_gridUid, testMap.Grid.Comp, tile, testMap.Tile.Tile);
                    if (tile != Vector2i.Zero)
                        SEntMan.SpawnEntity(WallPrototype, mapSystem.GridTileToLocal(_gridUid, testMap.Grid.Comp, tile));
                }
            }

            SEntMan.EnsureComponent<GridAtmosphereComponent>(_gridUid);
            _anomalyUid = SEntMan.SpawnEntity(prototype ?? _anomalyPrototype, new EntityCoordinates(_gridUid, 0.5f, 0.5f));
        });

        await Server.WaitRunTicks(30);
    }

    private GasMixture Air()
        => SEntMan.System<AtmosphereSystem>().GetTileMixture((_gridUid, null, null), null, Vector2i.Zero, excite: true)!;

    /// <summary>
    ///     Fills the cell with gases at these partial pressures, and has the anomaly look at it on the next tick.
    /// </summary>
    /// <returns>The seconds the anomaly's update then covers.</returns>
    private async Task<float> BreatheAsync(params (Gas Gas, float Pressure)[] gases)
    {
        const float waited = 1.5f;
        await Server.WaitPost(() =>
        {
            var air = Air();
            air.Clear();
            air.Temperature = Atmospherics.T20C;
            foreach (var (gas, pressure) in gases)
                air.SetMoles(gas, pressure * air.Volume / (Atmospherics.R * air.Temperature));

            SEntMan.GetComponent<AnomalyGasConsumerComponent>(_anomalyUid).Accumulator = waited;
        });

        await Server.WaitRunTicks(1);
        return waited + (float)Server.ResolveDependency<IGameTiming>().TickPeriod.TotalSeconds;
    }

    [Test]
    public async Task TestTheTwoMainGasesAddUpAndAreUsedUp()
    {
        await SetUpAnomaly();
        var stability = 0f;
        var severity = 0f;
        var health = 0f;
        await Server.WaitPost(() =>
        {
            // Below 1, so that health going either way shows.
            SEntMan.System<AnomalySystem>().ChangeAnomalyHealth(_anomalyUid, -0.3f);
            var anomalyComponent = SEntMan.GetComponent<AnomalyComponent>(_anomalyUid);
            (stability, severity, health) = (anomalyComponent.Stability, anomalyComponent.Severity, anomalyComponent.Health);
        });

        // The most of all is nitrogen, which counts for nothing; oxygen is third.
        var seconds = await BreatheAsync((Gas.Nitrogen, 200f), (Gas.Oxygen, 20f), (SecondaryGas, 30f), (PrimaryGas, 60f));

        await Server.WaitAssertion(() =>
        {
            const float primaryScale = 0.5f; // (60 - 10) / (110 - 10)
            const float secondaryScale = 0.2f; // (30 - 10) / (110 - 10)
            const float secondaryWeight = secondaryScale * 0.5f;
            var primary = SProtoMan.Index(_primaryEffect);
            var secondary = SProtoMan.Index(_secondaryEffect);
            float Sum(float ofPrimary, float ofSecondary) => ofPrimary * primaryScale + ofSecondary * secondaryWeight;

            var consumer = SEntMan.GetComponent<AnomalyGasConsumerComponent>(_anomalyUid);
            var anomaly = SEntMan.GetComponent<AnomalyComponent>(_anomalyUid);
            var air = Air();
            var molesPerPressure = air.Volume / (Atmospherics.R * Atmospherics.T20C);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(consumer.PrimaryGas, Is.EqualTo(PrimaryGas));
                Assert.That(consumer.SecondaryGas, Is.EqualTo(SecondaryGas));
                Assert.That(consumer.PrimaryScalingFactor, Is.EqualTo(primaryScale).Within(0.001f));
                Assert.That(consumer.SecondaryScalingFactor, Is.EqualTo(secondaryScale).Within(0.001f));

                Assert.That(consumer.PointMultiplier, Is.EqualTo(1f + Sum(primary.PointMultiplier - 1f, secondary.PointMultiplier - 1f)).Within(0.001f));
                Assert.That(consumer.PulseFrequencyMultiplier, Is.EqualTo(1f + Sum(primary.PulseFrequencyMultiplier - 1f, secondary.PulseFrequencyMultiplier - 1f)).Within(0.001f));
                Assert.That(consumer.DecayBuffer, Is.EqualTo(1f + Sum(primary.DecayBuffer - 1f, secondary.DecayBuffer - 1f)).Within(0.001f));
                Assert.That(consumer.PulsePowerMultiplier, Is.EqualTo(1f + Sum(primary.PulsePowerMultiplier - 1f, secondary.PulsePowerMultiplier - 1f)).Within(0.001f));

                Assert.That(anomaly.Stability - stability, Is.EqualTo(Sum(primary.StabilityModifier, secondary.StabilityModifier) * seconds).Within(0.0005f));
                Assert.That(anomaly.Severity - severity, Is.EqualTo(Sum(primary.SeverityModifier, secondary.SeverityModifier) * seconds).Within(0.0005f));
                Assert.That(anomaly.Health - health, Is.EqualTo(Sum(primary.HealthModifier, secondary.HealthModifier) * seconds).Within(0.0005f));

                Assert.That(air.GetMoles(PrimaryGas), Is.EqualTo(60f * molesPerPressure - consumer.ConsumptionRate * primaryScale * seconds).Within(0.01f));
                Assert.That(air.GetMoles(SecondaryGas), Is.EqualTo(30f * molesPerPressure - consumer.ConsumptionRate * secondaryScale * seconds).Within(0.01f));
                Assert.That(air.GetMoles(Gas.Oxygen), Is.EqualTo(20f * molesPerPressure).Within(0.01f), "A third gas was used up.");
                Assert.That(air.GetMoles(Gas.Nitrogen), Is.EqualTo(200f * molesPerPressure).Within(0.01f), "Nitrogen was used up.");
            }
        });
    }

    /// <summary>
    ///     Gases change how long it is until the next pulse as soon as they come and go, and how long the one after that takes.
    /// </summary>
    [Test]
    public async Task TestGasesChangeHowOftenItPulses()
    {
        await SetUpAnomaly();
        var anomalySystem = SEntMan.System<AnomalySystem>();
        var anomaly = SEntMan.GetComponent<AnomalyComponent>(_anomalyUid);
        var timing = Server.ResolveDependency<IGameTiming>();
        // At full strength, so it is the prototype's own.
        var frequency = SProtoMan.Index(_primaryEffect).PulseFrequencyMultiplier;
        const float strong = 200f;

        double Remaining() => (anomaly.NextPulseTime - timing.CurTime).TotalSeconds;

        var before = 0d;
        await Server.WaitPost(() =>
        {
            anomalySystem.RefreshPulseTimer(_anomalyUid);
            before = Remaining();
            Assert.That(before, Is.EqualTo(anomalySystem.GetPulseLength(anomaly).TotalSeconds).Within(0.01), "Nothing is acting on it yet.");
        });

        await BreatheAsync((PrimaryGas, strong));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Remaining(), Is.EqualTo(before / frequency).Within(1), "The wait should follow the gas.");

            anomalySystem.RefreshPulseTimer(_anomalyUid);
            Assert.That(Remaining(), Is.EqualTo(anomalySystem.GetPulseLength(anomaly).TotalSeconds / frequency).Within(0.01),
                "The next wait should follow the gas too.");
            before = Remaining();
        });

        await BreatheAsync((Gas.Nitrogen, strong));
        await Server.WaitAssertion(() =>
            Assert.That(Remaining(), Is.EqualTo(before * frequency).Within(1), "With the gas gone the wait should be as it was."));
    }

    /// <summary>
    ///     A scanner counts down the last seconds to a pulse, and must stop if gas puts the pulse off.
    /// </summary>
    [Test]
    public async Task TestScannerCountdownEndsWhenGasPutsAPulseOff()
    {
        await SetUpAnomaly(_quickAnomalyPrototype);
        var scannerUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            scannerUid = SEntMan.SpawnEntity(ScannerPrototype, new EntityCoordinates(_gridUid, 0.5f, 0.5f));
            SEntMan.System<AnomalyScannerSystem>().UpdateScannerWithNewAnomaly(scannerUid, _anomalyUid);
        });

        int Countdown()
        {
            SEntMan.System<SharedAppearanceSystem>().TryGetData(scannerUid, AnomalyScannerVisuals.AnomalyNextPulse, out int seconds);
            return seconds;
        }

        // How long that takes depends on the behavior the anomaly gets at random.
        for (var i = 0; i < 3000 && Countdown() == 0; i++)
        {
            await Server.WaitRunTicks(1);
        }

        Assert.That(Countdown(), Is.Positive, "The test needs the scanner to be counting down.");
        await BreatheAsync((PrimaryGas, 200f));
        await Server.WaitAssertion(() => Assert.That(Countdown(), Is.Zero));
    }

    [Test]
    public async Task TestGasesChangeHowHardItPulses()
    {
        await SetUpAnomaly();
        var listenerSystem = SEntMan.System<KsTestAnomalyPulseListenerSystem>();
        await Server.WaitPost(() => SEntMan.EnsureComponent<TestListenerComponent>(_anomalyUid));

        await Server.WaitPost(() => SEntMan.System<AnomalySystem>().DoAnomalyPulse(_anomalyUid));
        await BreatheAsync((PrimaryGas, 200f));
        await Server.WaitPost(() => SEntMan.System<AnomalySystem>().DoAnomalyPulse(_anomalyUid));

        await Server.WaitAssertion(() =>
        {
            var powers = listenerSystem.GetEvents(_anomalyUid).Select(ev => ev.PowerModifier).ToArray();
            Assert.That(powers, Has.Length.EqualTo(2));
            // Against its own first pulse, as the behavior it gets at random has a say in both.
            Assert.That(powers[1] / powers[0], Is.EqualTo(SProtoMan.Index(_primaryEffect).PulsePowerMultiplier).Within(0.001f));
        });
    }

    /// <summary>
    ///     Clients are told only of changes they could notice, or every anomaly breathing gas would send its state all the time.
    /// </summary>
    [Test]
    public async Task TestOnlyChangesThatMatterAreSent()
    {
        await SetUpAnomaly();
        var consumer = SEntMan.GetComponent<AnomalyGasConsumerComponent>(_anomalyUid);

        await BreatheAsync((PrimaryGas, 60f));
        await Server.WaitAssertion(() => Assert.That(consumer.PrimaryScalingFactor, Is.EqualTo(0.5f).Within(0.001f)));
        await BreatheAsync((PrimaryGas, 62f));
        await Server.WaitAssertion(() => Assert.That(consumer.PrimaryScalingFactor, Is.EqualTo(0.5f).Within(0.001f), "A change too small to notice was sent."));
        await BreatheAsync((PrimaryGas, 90f));
        await Server.WaitAssertion(() => Assert.That(consumer.PrimaryScalingFactor, Is.EqualTo(0.8f).Within(0.001f), "A large change wasn't sent."));
    }

    /// <summary>
    ///     A second gas too thin to count, or without an effect, takes no part; a main one like that ends every effect.
    /// </summary>
    [Test]
    public async Task TestThinOrPlainGasesDoNothing()
    {
        await SetUpAnomaly();
        var consumer = SEntMan.GetComponent<AnomalyGasConsumerComponent>(_anomalyUid);

        await BreatheAsync((PrimaryGas, 60f), (SecondaryGas, 5f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(consumer.SecondaryScalingFactor, Is.Zero);
            Assert.That(consumer.PointMultiplier, Is.EqualTo(1.5f).Within(0.001f));
        });

        await BreatheAsync((PrimaryGas, 60f), (Gas.Oxygen, 70f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(consumer.PrimaryGas, Is.Null, "The main gas has no effect, so nothing should be acting on it.");
            Assert.That(consumer.PointMultiplier, Is.EqualTo(1f));
        });

        await BreatheAsync((PrimaryGas, 60f), (Gas.Oxygen, 40f));
        await Server.WaitAssertion(() => Assert.That(consumer.PointMultiplier, Is.EqualTo(1.5f).Within(0.001f)));

        await BreatheAsync((PrimaryGas, 5f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(consumer.PrimaryGas, Is.Null, "The gas is too thin.");
            Assert.That(consumer.PointMultiplier, Is.EqualTo(1f));
        });
    }
}

public sealed partial class KsTestAnomalyPulseListenerSystem : TestListenerSystem<AnomalyPulseEvent>;
