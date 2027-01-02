#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.Piping.Binary.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Piping.Binary.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Every device that moves fluid, drawing from a pipe of nothing but liquid, which is close to a vacuum. A device that
///         forces its flow has to empty the pipe; one that lets it pass has nothing to push with.
/// </summary>
[TestOf(typeof(GasMixture))]
public sealed class KsLiquidOnlyDeviceTests : KsFluidmosDeviceTestBase
{
    private const float InletWater = 100f;

    // Below what pumps are set to out of the box, or they'd have nothing to do.
    private const float OutletPressure = 0.5f * Atmospherics.OneAtmosphere;

    // A generous cap: they take a share of what is left in each update.
    private const int MostUpdates = 300;

    /// <param name="Inlets">The nodes it draws from.</param>
    /// <param name="Outlet">The node it moves liquid to, or null for its tile.</param>
    /// <param name="Component">What has to be switched on, if anything.</param>
    public sealed record Device(EntProtoId Prototype, string[] Inlets, string? Outlet, string? Component = null)
    {
        public override string ToString()
        {
            return Prototype.Id;
        }
    }

    private static readonly Device[] Draining =
    [
        new("GasVolumePump", ["inlet"], "outlet", "GasVolumePump"),
        new("GasPressurePump", ["inlet"], "outlet", "GasPressurePump"),
        new("GasFilter", ["inlet"], "outlet", "GasFilter"),
        new("GasMixer", ["inlet", "filter"], "outlet", "GasMixer"),
        new("MolarMixer", ["inlet", "filter"], "outlet", "MolarMixer"),
        new("GasOutletInjector", ["pipe"], null, "GasOutletInjector"),
        new("KsPhaseSeparator", ["inlet"], "filter"),
        // Forces nothing, but lets the room's air into the pipe, and with it the pressure to let the liquid out.
        new("GasPassiveVent", ["pipe"], null),
    ];

    private static readonly Device[] Passing =
    [
        new("GasPassiveGate", ["inlet"], "outlet"),
        new("GasPressureRegulator", ["inlet"], "outlet"),
        new("PressureControlledValve", ["inlet"], "outlet"),
        new("KsThresholdGate", ["inlet"], "outlet", "KsThresholdGate"),
        new("KsExpansionValve", ["inlet"], "outlet"),
        new("GasRecycler", ["inlet"], "outlet"),
        new("HeatExchanger", ["inlet"], "outlet"),
        // Runs on power, but supplies no more than its pipe's pressure allows, so that an empty pipe shows.
        new("GasVentPump", ["pipe"], null, "GasVentPump"),
    ];

    /// <summary>
    ///     Against pressure, down to the last drop, and no slower for a trace of gas.
    /// </summary>
    [Test]
    public async Task DevicesThatDrawEmptyAPipeOfOnlyLiquid([ValueSource(nameof(Draining))] Device device, [Values(0f, 0.00001f)] float traceMoles)
    {
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnPowered(testMap, device.Prototype);

        await Pair.Server.WaitAssertion(() =>
        {
            var inlets = SetUp(deviceUid, device);
            inlets.ForEach(air => air.SetMoles(Gas.Nitrogen, traceMoles));
            var outlet = device.Outlet is { } outletName ? NodeAir(deviceUid, outletName) : null;
            if (outlet != null)
                FillWithAir(outlet);

            for (var i = 0; i < MostUpdates && inlets.Any(air => Water(air) > 0f); i++)
                UpdateDevice(testMap, deviceUid);

            var moved = outlet != null ? Water(outlet) : ReleasedWater(testMap, deviceUid);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(inlets.Sum(air => Water(air)), Is.Zero, $"{device} left liquid in a pipe with no gas.");
                Assert.That(moved, Is.EqualTo(InletWater * inlets.Count).Within(0.1f), $"{device} lost some of the liquid.");
            }
        });
    }

    [Test]
    public async Task DevicesThatOnlyLetItPassMoveNoLiquidAgainstPressure([ValueSource(nameof(Passing))] Device device)
    {
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnPowered(testMap, device.Prototype);

        await Pair.Server.WaitAssertion(() =>
        {
            var inlet = SetUp(deviceUid, device).Single();
            if (device.Outlet is { } outletName)
                FillWithAir(NodeAir(deviceUid, outletName));

            for (var i = 0; i < 10; i++)
                UpdateDevice(testMap, deviceUid);

            Assert.That(Water(inlet), Is.EqualTo(InletWater).Within(0.01f), $"{device} moved liquid with no pressure behind it.");
        });
    }

    /// <summary>
    ///     Into a vacuum a little liquid crosses, and then the two pipes are level: it doesn't go back and forth between them,
    ///         even with a trace of gas for it to follow.
    /// </summary>
    [Test]
    public async Task LiquidComesToRestBetweenTwoPipesWithoutPressure(
        [Values("GasPassiveGate", "KsExpansionValve", "GasRecycler", "HeatExchanger")] string prototype,
        [Values(0f, 0.0001f)] float traceMoles)
    {
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnDevice(testMap, prototype);

        await Pair.Server.WaitAssertion(() =>
        {
            var inlet = SetUp(deviceUid, new Device(prototype, ["inlet"], "outlet")).Single();
            inlet.SetMoles(Gas.Nitrogen, traceMoles);
            var outlet = NodeAir(deviceUid, "outlet");
            outlet.Clear();

            const int settling = 20;
            var before = InletWater;
            for (var i = 0; i < 2 * settling; i++)
            {
                UpdateDevice(testMap, deviceUid);
                var after = Water(inlet);
                if (i >= settling)
                    Assert.That(after, Is.EqualTo(before).Within(0.01f), "Liquid still moves between two pipes without pressure.");

                before = after;
            }

            var evaporated = EvaporatedWater(inlet) + EvaporatedWater(outlet);
            Assert.That(Water(inlet) + Water(outlet) + evaporated, Is.EqualTo(InletWater).Within(0.01f), "Liquid was lost.");
        });
    }

    /// <summary>
    ///     The little that a pipe with liquid in it presses with still moves some into a pipe that presses with less, which
    ///         need not be quite empty: as much as the device's formula makes of it. A circulator goes by its gas, and takes none.
    /// </summary>
    [Test]
    public async Task LiquidSeepsIntoAPipeWithLessPressure([Values] bool radiator, [Values(0f, 0.25f, 0.5f)] float outletShare)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        EntProtoId prototype = radiator ? "HeatExchanger" : "GasRecycler";
        var deviceUid = await SpawnDevice(testMap, prototype);

        await server.WaitAssertion(() =>
        {
            var inlet = SetUp(deviceUid, new Device(prototype, ["inlet"], "outlet")).Single();
            var outlet = NodeAir(deviceUid, "outlet");
            FillWithAir(outlet);
            outlet.Multiply(outletShare * KsFluidmos.MinLiquidPressure / OutletPressure);
            var expected = InletWater * (radiator ? RadiatorShare() : server.System<GasReyclerSystem>().PassiveTransferVol(inlet, outlet) / inlet.Volume);

            UpdateDevice(testMap, deviceUid);

            // The radiator lets some of what it takes evaporate.
            Assert.That(Water(outlet) + EvaporatedWater(outlet), Is.EqualTo(expected).Within(1f).Percent, $"{prototype} held back liquid that nothing stops.");

            float RadiatorShare()
            {
                var conductance = server.EntMan.GetComponent<HeatExchangerComponent>(deviceUid).G;
                var pressurePerMole = Atmospherics.R * (inlet.Temperature / inlet.FreeVolume + outlet.Temperature / outlet.FreeVolume);
                var moles = (inlet.Pressure - outlet.Pressure) * (1f - MathF.Exp(-conductance * pressurePerMole * UpdateSeconds)) / pressurePerMole;
                return moles / inlet.KsDrawableMoles;
            }
        });
    }

    /// <summary>
    ///     A manual valve joins its two pipes' nets, whatever they hold.
    /// </summary>
    [Test]
    public async Task AnOpenManualValveSharesLiquid()
    {
        EntProtoId prototype = "GasValve";
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var valveUid = await SpawnDevice(testMap, prototype);
        var valveComponent = server.EntMan.GetComponent<GasValveComponent>(valveUid);

        await server.WaitPost(() =>
        {
            server.System<GasValveSystem>().Set(valveUid, valveComponent, false);
        });
        await server.WaitRunTicks(5);

        await server.WaitPost(() =>
        {
            Assert.That(NodeAir(valveUid, valveComponent.OutletName).Fluid, Is.Null, "precondition: the outlet is dry");
            FillWithWater(NodeAir(valveUid, valveComponent.InletName));
            server.System<GasValveSystem>().Set(valveUid, valveComponent, true);
        });
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(Water(NodeAir(valveUid, valveComponent.OutletName)), Is.GreaterThan(0f), "An open valve kept liquid from the other pipe.");
        });
    }

    private List<GasMixture> SetUp(EntityUid deviceUid, Device device)
    {
        var entityManager = Pair.Server.EntMan;
        if (device.Component is { } componentName)
        {
            // By name, as they have nothing in common but this field.
            var component = entityManager.GetComponent(deviceUid, entityManager.ComponentFactory.GetRegistration(componentName).Type);
            var type = component.GetType();
            type.GetField("Enabled")?.SetValue(component, true);
            type.GetProperty("Enabled")?.SetValue(component, true);
        }

        var inlets = device.Inlets.Select(name => NodeAir(deviceUid, name)).ToList();
        inlets.ForEach(FillWithWater);
        return inlets;
    }

    private static void FillWithWater(GasMixture air)
    {
        air.Clear();
        air.Temperature = Atmospherics.T20C;
        air.Fluid = new KsFluidMixture();
        air.Fluid.AddLiquid(WaterKey, InletWater);
    }

    private static void FillWithAir(GasMixture air)
    {
        air.Clear();
        air.Temperature = Atmospherics.T20C;
        air.SetMoles(Gas.Nitrogen, OutletPressure * air.Volume / (Atmospherics.R * air.Temperature));
    }
}
