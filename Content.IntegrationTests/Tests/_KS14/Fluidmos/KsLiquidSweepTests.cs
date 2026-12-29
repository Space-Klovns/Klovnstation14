#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._FarHorizons.Power.Generation.FissionGenerator;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Piping.Binary.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Devices work their flow out for gas, and the liquid swept along moves the pressures further: from a big net mostly full
///         of liquid into a small one, it must neither turn the flow back nor take the pressure past what the device aims for.
/// </summary>
[TestOf(typeof(KsSweepLimit))]
public sealed class KsLiquidSweepTests : KsFluidmosDeviceTestBase
{
    private static readonly EntProtoId RadiatorPrototype = "HeatExchanger";
    private static readonly EntProtoId ReactorPrototype = "NuclearReactorDebug";
    private static readonly EntProtoId TurbinePrototype = "Turbine";

    private const float BigVolume = 2000f;
    private const float SmallVolume = 200f;
    private const float LiquidShare = 0.8f;
    private const float HighPressure = 10f * Atmospherics.OneAtmosphere;

    private const int Updates = 40;

    // Far more than any flow here takes to come level.
    private const int MostUpdates = 1000;

    /// <param name="Component">What has to be switched on, if anything.</param>
    /// <param name="Highest">The pressure the device fills its outlet to, or the inlet's to begin with if it only lets it pass.</param>
    /// <param name="Threshold">What its threshold has to be for it to open.</param>
    /// <param name="Limited">
    ///     Whether <see cref="KsSweepLimit"/> is what holds the liquid back. The passive gate, the regulator and the valves don't
    ///         use it: they pass liquid apart from the gas, by the orifice law, which has a limit of its own. Nor does the
    ///         pressure pump, which draws liquid as pseudo-moles that fill less room than the gas they stand for.
    /// </param>
    public sealed record Device(
        EntProtoId Prototype,
        string[] Inlets,
        string? Component = null,
        float Highest = HighPressure,
        float? Threshold = null,
        bool Limited = false)
    {
        public override string ToString()
        {
            return Prototype.Id;
        }
    }

    private static readonly Device[] Devices =
    [
        new("HeatExchanger", ["inlet"], Limited: true),
        new("GasRecycler", ["inlet"], Limited: true),
        new("GasPassiveGate", ["inlet"]),
        new("GasPressureRegulator", ["inlet"], "GasPressureRegulator", Threshold: Atmospherics.OneAtmosphere),
        new("PressureControlledValve", ["inlet"], "PressureControlledValve", Threshold: -HighPressure),
        new("KsThresholdGate", ["inlet"], "KsThresholdGate"),
        new("KsExpansionValve", ["inlet"]),
        new("GasVolumePump", ["inlet"], "GasVolumePump", GasVolumePumpComponent.DefaultHigherThreshold, Limited: true),
        new("GasPressurePump", ["inlet"], "GasPressurePump", Atmospherics.MaxOutputPressure),
        new("GasFilter", ["inlet"], "GasFilter", Atmospherics.MaxOutputPressure, Limited: true),
        new("GasMixer", ["inlet", "filter"], "GasMixer", Atmospherics.MaxOutputPressure, Limited: true),
        new("MolarMixer", ["inlet", "filter"], "MolarMixer", Atmospherics.MaxOutputPressure, Limited: true),
        new(ReactorPrototype, ["inlet"], Highest: Atmospherics.MaxOutputPressure, Limited: true),
        new(TurbinePrototype, ["inlet"], Highest: Atmospherics.MaxOutputPressure, Limited: true),
    ];

    [Test]
    public async Task SweptLiquidNeverOverfillsTheOutlet([ValueSource(nameof(Devices))] Device device)
    {
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnPowered(testMap, device.Prototype);

        await Pair.Server.WaitAssertion(() =>
        {
            SwitchOn(deviceUid, device);
            var inlets = device.Inlets.Select(name => NodeAir(deviceUid, name)).ToList();
            inlets.ForEach(inlet => Fill(inlet, BigVolume, HighPressure, LiquidShare));
            var outlet = NodeAir(deviceUid, "outlet");
            Fill(outlet, SmallVolume, Atmospherics.OneAtmosphere, 0f);
            var states = new List<(List<GasMixture> Inlets, GasMixture Outlet)>();

            var highest = 0f;
            for (var i = 0; i < Updates; i++)
            {
                states.Add((inlets.Select(inlet => inlet.Clone()).ToList(), outlet.Clone()));
                UpdateDevice(testMap, deviceUid);
                highest = MathF.Max(highest, outlet.Pressure);
            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Water(outlet), Is.GreaterThan(0f), $"{device} moved no liquid, so this proves nothing.");
                // A little over, for the heat of what is moved.
                Assert.That(highest, Is.LessThanOrEqualTo(1.05f * device.Highest), $"Liquid took {device}'s outlet past what it aims for.");
            }

            // Last, as it runs the device again.
            if (device.Limited)
                Assert.That(states.Any(state => WouldOverfill(state.Inlets, state.Outlet)), $"{device} never had more liquid coming along than fits, so this proves nothing.");

            // The same flow, had its share of the liquid come along whole. Ice takes up the same room and stays behind, so nothing
            //      limits the flow of the gas around it.
            bool WouldOverfill(List<GasMixture> inletsBefore, GasMixture outletBefore)
            {
                outlet.CopyFrom(outletBefore);
                foreach (var (inlet, before) in inlets.Zip(inletsBefore))
                {
                    inlet.CopyFrom(before);
                    inlet.Fluid!.SetAmount(WaterKey, new KsFluidAmount(Water(before), 0f, 0f));
                }

                UpdateDevice(testMap, deviceUid);
                var swept = inlets.Zip(inletsBefore).Sum(pair => Water(pair.Second) * (1f - pair.First.TotalMoles / pair.Second.TotalMoles));
                return outlet.KsPressureWithCondensedUnits(Water(outlet) + swept) > 1.05f * device.Highest;
            }
        });
    }

    /// <summary>
    ///     A reactor and a turbine take their inlet in whatever the pressures, and liquid that fits goes along as it always did:
    ///         all of it through the reactor, and its share of the inlet's volume through the turbine.
    /// </summary>
    [Test]
    public async Task WhatFitsGoesThroughWhole([Values] bool reactor, [Values(HighPressure, 2f * Atmospherics.MaxOutputPressure)] float pressure)
    {
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnPowered(testMap, reactor ? ReactorPrototype : TurbinePrototype);

        await Pair.Server.WaitAssertion(() =>
        {
            var inlet = NodeAir(deviceUid, "inlet");
            Fill(inlet, BigVolume, pressure, 0.5f);
            Fill(NodeAir(deviceUid, "outlet"), BigVolume, 0f, 0f);
            var water = Water(inlet);
            var expected = reactor
                ? 0f
                : water * (1f - Pair.Server.EntMan.GetComponent<TurbineComponent>(deviceUid).FlowRate * Pair.Server.System<AtmosphereSystem>().PumpSpeedup() * UpdateSeconds / BigVolume);

            UpdateDevice(testMap, deviceUid);

            Assert.That(Water(inlet), Is.EqualTo(expected).Within(0.0001f * water), "Liquid that had room was held back.");
        });
    }

    /// <summary>
    ///     The radiator is the one device that lets the flow turn round, so an overshoot goes on forever.
    /// </summary>
    [Test]
    public async Task RadiatorNeverSloshesLiquidBetweenItsNets([Values(SmallVolume, BigVolume)] float outletVolume)
    {
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnDevice(testMap, RadiatorPrototype);

        await Pair.Server.WaitAssertion(() =>
        {
            var inlet = NodeAir(deviceUid, "inlet");
            var outlet = NodeAir(deviceUid, "outlet");
            Fill(inlet, BigVolume, HighPressure, LiquidShare);
            Fill(outlet, outletVolume, Atmospherics.OneAtmosphere, 0f);
            var gas = inlet.GetMoles(Gas.Nitrogen) + outlet.GetMoles(Gas.Nitrogen);
            var water = Water(inlet);

            var waters = new List<float> { Water(outlet) };
            var pressures = new List<float> { outlet.Pressure };
            for (var i = 0; i < MostUpdates && MathF.Abs(outlet.Pressure - inlet.Pressure) > 0.005f * inlet.Pressure; i++)
            {
                UpdateDevice(testMap, deviceUid);
                waters.Add(Water(outlet));
                pressures.Add(outlet.Pressure);
            }

            // Level isn't at rest: what sloshes passes through level.
            for (var i = 0; i < Updates; i++)
            {
                UpdateDevice(testMap, deviceUid);
                waters.Add(Water(outlet));
                pressures.Add(outlet.Pressure);
            }

            var backwards = Enumerable.Range(1, waters.Count - 1).Sum(i => MathF.Max(0f, waters[i - 1] - waters[i]));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(waters.Max(), Is.GreaterThan(0f), "No liquid was swept along, so this proves nothing.");
                Assert.That(backwards, Is.LessThan(0.01f * waters.Max()), $"The liquid flowed back: {string.Join(" ", waters)}");
                Assert.That(pressures.Max(), Is.LessThan(HighPressure), $"The outlet went over the pressure that drove the flow: {string.Join(" ", pressures)}");
                Assert.That(outlet.Pressure, Is.EqualTo(inlet.Pressure).Within(1f).Percent, "The two nets didn't come level.");
                Assert.That(inlet.GetMoles(Gas.Nitrogen) + outlet.GetMoles(Gas.Nitrogen), Is.EqualTo(gas).Within(0.1f).Percent, "Gas was made or lost.");
                // The radiator lets a little of it evaporate.
                Assert.That(Water(inlet) + Water(outlet) + EvaporatedWater(inlet) + EvaporatedWater(outlet), Is.EqualTo(water).Within(0.1f).Percent, "Water was made or lost.");
            }
        });
    }

    /// <summary>
    ///     An empty pipe is as cold as space, and hot gas into a cold one raises its pressure more than the radiator reckons, so
    ///         even gas alone can overshoot at first. It still has to settle.
    /// </summary>
    [Test]
    public async Task RadiatorSettlesHoweverHotItsNets([Values(280f, 360f)] float inletTemperature, [Values] bool emptyOutlet)
    {
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnDevice(testMap, RadiatorPrototype);

        await Pair.Server.WaitAssertion(() =>
        {
            var inlet = NodeAir(deviceUid, "inlet");
            var outlet = NodeAir(deviceUid, "outlet");
            Fill(inlet, BigVolume, HighPressure, LiquidShare, inletTemperature);
            Fill(outlet, SmallVolume, emptyOutlet ? 0f : Atmospherics.OneAtmosphere, 0f, emptyOutlet ? Atmospherics.TCMB : Atmospherics.T20C);

            var waters = new List<float> { Water(outlet) };
            for (var i = 0; i < Updates; i++)
            {
                UpdateDevice(testMap, deviceUid);
                waters.Add(Water(outlet));
            }

            var last = waters.TakeLast(Updates / 4).ToList();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(waters.Max(), Is.GreaterThan(0f), "No liquid was swept along, so this proves nothing.");
                Assert.That(last.Max() - last.Min(), Is.LessThan(0.01f * waters.Max()), $"The liquid never came to rest: {string.Join(" ", waters)}");
            }
        });
    }

    /// <summary>
    ///     A trace of liquid takes up no room to speak of, so the flow hardly notices it, however differently the two nets are
    ///         heated: without any, it is upstream's.
    /// </summary>
    [Test]
    public async Task ATraceOfLiquidLeavesTheFlowAsItIs([Values(100f, 900f)] float inletTemperature)
    {
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnDevice(testMap, RadiatorPrototype);

        await Pair.Server.WaitAssertion(() =>
        {
            var inlet = NodeAir(deviceUid, "inlet");
            var outlet = NodeAir(deviceUid, "outlet");

            float Moved(float liquidShare)
            {
                Fill(inlet, BigVolume, HighPressure, liquidShare, inletTemperature);
                Fill(outlet, SmallVolume, Atmospherics.OneAtmosphere, 0f);
                var before = outlet.TotalMoles;
                UpdateDevice(testMap, deviceUid);
                return outlet.TotalMoles - before;
            }

            // Upstream's formula, before Fluidmos touched it.
            var conductance = Pair.Server.EntMan.GetComponent<HeatExchangerComponent>(deviceUid).G;
            var pressurePerMole = Atmospherics.R * (Atmospherics.T20C / SmallVolume + inletTemperature / BigVolume);
            var upstream = (HighPressure - Atmospherics.OneAtmosphere) * (1f - MathF.Exp(-conductance * pressurePerMole * UpdateSeconds)) / pressurePerMole;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Moved(0f), Is.EqualTo(upstream).Within(0.01f).Percent, "The dry flow isn't upstream's.");
                Assert.That(Moved(0.00001f), Is.EqualTo(upstream).Within(0.5f).Percent, "A trace of liquid changed the flow.");
            }
        });
    }

    private void SwitchOn(EntityUid deviceUid, Device device)
    {
        if (device.Component is not { } componentName)
            return;

        // By name, as they have nothing in common but these fields.
        var entityManager = Pair.Server.EntMan;
        var component = entityManager.GetComponent(deviceUid, entityManager.ComponentFactory.GetRegistration(componentName).Type);
        Set("Enabled", true);
        Set("TargetPressure", device.Highest);
        Set("TargetTemperature", Atmospherics.T20C);
        if (device.Threshold is { } threshold)
            Set("Threshold", threshold);

        void Set(string name, object value)
        {
            component.GetType().GetField(name)?.SetValue(component, value);
            component.GetType().GetProperty(name)?.SetValue(component, value);
        }
    }

    private static void Fill(GasMixture air, float volume, float pressure, float liquidShare, float temperature = Atmospherics.T20C)
    {
        air.Clear();
        air.Volume = volume;
        air.Temperature = temperature;
        if (liquidShare > 0f)
        {
            air.Fluid = new KsFluidMixture();
            air.Fluid.AddLiquid(WaterKey, liquidShare * volume / KsFluidmos.LitersPerUnit);
        }

        air.SetMoles(Gas.Nitrogen, pressure * air.FreeVolume / (Atmospherics.R * air.Temperature));
    }
}
