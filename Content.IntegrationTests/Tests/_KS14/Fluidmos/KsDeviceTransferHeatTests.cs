#nullable enable
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Atmos;
using Content.Server._KS14.Atmos.Piping.Trinary.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Binary.Components;
using Content.Server.Atmos.Piping.Trinary.Components;
using Content.Server.Atmos.Piping.Unary.Components;
using Content.Shared._KS14.Atmos;
using Content.Shared._KS14.Atmos.ThresholdGate;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     The devices that pump or pass gas pay for it in heat: one that compresses puts its whole work into the gas and the room,
///         and one that only lets gas through throttles it. Radiators, circulators, passive vents, manual valves, nuclear
///         reactors and their turbines don't: they trade heat in ways of their own, or join their nets. The heat is counted over everything the device touches, so a
///         device that forgets it, or drops part of it, fails. What <see cref="KsTransferThermoSystem"/> works out is
///         <c>KsTransferThermoTests</c>'s to check; that each device asks it, with the right pressures, is checked here.
/// </summary>
[TestOf(typeof(KsTransferThermoSystem))]
public sealed class KsDeviceTransferHeatTests : KsFluidmosDeviceTestBase
{
    /// <summary>
    ///     A way through a device, from one node to another, or to or from its tile where the node is null.
    /// </summary>
    public sealed record Route(string Name, EntProtoId Prototype, string? From, string? To, Action<IEntityManager, EntityUid>? SetUp = null)
    {
        public override string ToString()
        {
            return Name;
        }
    }

    // Not nitrogen, so that a filter can tell it from air and a scrubber takes it.
    private const Gas MovedGas = Gas.CarbonDioxide;

    private const float LowPressure = 0.5f * Atmospherics.OneAtmosphere;
    private const float HighPressure = 0.9f * Atmospherics.OneAtmosphere;

#pragma warning disable RA0002 // Set by windows and air alarms otherwise.
    private static readonly Route[] Compressing =
    [
        new("pressure pump", "GasPressurePump", "inlet", "outlet",
            (entityManager, uid) => entityManager.GetComponent<GasPressurePumpComponent>(uid).Enabled = true),
        new("volume pump", "GasVolumePump", "inlet", "outlet",
            (entityManager, uid) => entityManager.GetComponent<GasVolumePumpComponent>(uid).Enabled = true),
        new("filter, filtered out", "GasFilter", "inlet", "filter", (entityManager, uid) => SetUpFilter(entityManager, uid, MovedGas)),
        new("filter, passed through", "GasFilter", "inlet", "outlet", (entityManager, uid) => SetUpFilter(entityManager, uid, Gas.Oxygen)),
        new("mixer, first inlet", "GasMixer", "inlet", "outlet", (entityManager, uid) => SetUpMixer(entityManager, uid, 1f)),
        new("mixer, second inlet", "GasMixer", "filter", "outlet", (entityManager, uid) => SetUpMixer(entityManager, uid, 0f)),
        new("molar mixer, first inlet", "MolarMixer", "inlet", "outlet", (entityManager, uid) => SetUpMolarMixer(entityManager, uid, 1f)),
        new("molar mixer, second inlet", "MolarMixer", "filter", "outlet", (entityManager, uid) => SetUpMolarMixer(entityManager, uid, 0f)),
        new("phase separator", "KsPhaseSeparator", "inlet", "outlet"),
        new("vent, releasing", "GasVentPump", "pipe", null, (entityManager, uid) => SetUpVent(entityManager, uid, VentPumpDirection.Releasing)),
        new("vent, siphoning", "GasVentPump", null, "pipe", (entityManager, uid) => SetUpVent(entityManager, uid, VentPumpDirection.Siphoning)),
        new("scrubber, scrubbing", "GasVentScrubber", null, "pipe"),
        new("scrubber, siphoning", "GasVentScrubber", null, "pipe",
            (entityManager, uid) => entityManager.GetComponent<GasVentScrubberComponent>(uid).PumpDirection = ScrubberPumpDirection.Siphoning),
        new("outlet injector", "GasOutletInjector", "pipe", null,
            (entityManager, uid) => entityManager.GetComponent<GasOutletInjectorComponent>(uid).Enabled = true),
    ];

    private static readonly Route[] Throttling =
    [
        new("passive gate", "GasPassiveGate", "inlet", "outlet"),
        new("pressure regulator", "GasPressureRegulator", "inlet", "outlet",
            (entityManager, uid) => entityManager.GetComponent<GasPressureRegulatorComponent>(uid).Threshold = Atmospherics.OneAtmosphere),
        new("pressure controlled valve", "PressureControlledValve", "inlet", "outlet"),
        new("threshold gate", "KsThresholdGate", "inlet", "outlet",
            (entityManager, uid) =>
            {
                var gateComponent = entityManager.GetComponent<KsThresholdGateComponent>(uid);
                gateComponent.Enabled = true;
                gateComponent.TargetTemperature = Atmospherics.T20C;
            }),
        new("expansion valve", "KsExpansionValve", "inlet", "outlet"),
        // Never hot enough to turn the gas into another, which changes its heat.
        new("recycler", "GasRecycler", "inlet", "outlet",
            (entityManager, uid) => entityManager.GetComponent<GasRecyclerComponent>(uid).MinTemp = float.PositiveInfinity),
        new("leaking tank", "OxygenTankFilled", null, null,
            (entityManager, uid) => entityManager.GetComponent<GasTankComponent>(uid).ReleaseValveOpen = true),
    ];

    private static void SetUpFilter(IEntityManager entityManager, EntityUid uid, Gas filtered)
    {
        var filterComponent = entityManager.GetComponent<GasFilterComponent>(uid);
        filterComponent.Enabled = true;
        filterComponent.FilterGases = [filtered];
    }

    private static void SetUpMixer(IEntityManager entityManager, EntityUid uid, float firstShare)
    {
        var mixerComponent = entityManager.GetComponent<GasMixerComponent>(uid);
        mixerComponent.Enabled = true;
        mixerComponent.InletOneConcentration = firstShare;
        mixerComponent.InletTwoConcentration = 1f - firstShare;
    }

    private static void SetUpMolarMixer(IEntityManager entityManager, EntityUid uid, float firstShare)
    {
        var mixerComponent = entityManager.GetComponent<MolarMixerComponent>(uid);
        mixerComponent.Enabled = true;
        mixerComponent.InletOneConcentration = firstShare;
    }

    private static void SetUpVent(IEntityManager entityManager, EntityUid uid, VentPumpDirection direction)
    {
        var ventComponent = entityManager.GetComponent<GasVentPumpComponent>(uid);
        ventComponent.PumpDirection = direction;
        ventComponent.PressureChecks = VentPressureBound.NoBound;
        ventComponent.PressureLockoutOverride = true;
    }
#pragma warning restore RA0002

    [Test]
    public async Task CompressingGasHeatsItAndTheRoomByTheWork([ValueSource(nameof(Compressing))] Route route)
    {
        var server = Pair.Server;
        // The share that comes back as electricity leaves the air, and would have to be counted apart.
        await OverrideCVar(Side.Server, KsCCVars.AtmosPumpHeatRecovery, 0f);
        await OverrideCVar(Side.Server, KsCCVars.AtmosUnpoweredHeatRecovery, 0f);
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnPowered(testMap, route.Prototype);

        await server.WaitAssertion(() =>
        {
            FreezeAir(testMap);
            route.SetUp?.Invoke(server.EntMan, deviceUid);
            var tile = TileAir(testMap);
            FillWithGas(tile, HighPressure);
            var source = route.From is { } from ? NodeAir(deviceUid, from) : tile;
            var destination = route.To is { } to ? NodeAir(deviceUid, to) : tile;
            FillWithGas(source, LowPressure);
            FillWithGas(destination, HighPressure);

            var gasThermoSystem = server.System<KsGasThermoSystem>();
            var temperature = KsThrottling.CompressedTemperature(gasThermoSystem.MixtureHeatCapacityRatio(source),
                server.CfgMan.GetCVar(KsCCVars.AtmosPumpEfficiency), Atmospherics.T20C, source.Pressure, destination.Pressure);

            AssertHeatGained(source, destination, tile, temperature - Atmospherics.T20C, () => UpdateDevice(testMap, deviceUid));
        });
    }

    [Test]
    public async Task ThrottlingGasCoolsIt([ValueSource(nameof(Throttling))] Route route)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnPowered(testMap, route.Prototype);

        await server.WaitAssertion(() =>
        {
            FreezeAir(testMap);
            route.SetUp?.Invoke(server.EntMan, deviceUid);
            var tile = TileAir(testMap);
            // Thin, so that the little a tank lets out shows.
            FillWithGas(tile, 1f);
            var source = route.From is { } from ? NodeAir(deviceUid, from) : server.EntMan.GetComponent<GasTankComponent>(deviceUid).Air;
            var destination = route.To is { } to ? NodeAir(deviceUid, to) : tile;
            // Less than a gas tank bursts at.
            FillWithGas(source, 10f * Atmospherics.OneAtmosphere);
            FillWithGas(destination, 1f);
            if (server.EntMan.TryGetComponent<PressureControlledValveComponent>(deviceUid, out var valveComponent))
                FillWithGas(NodeAir(deviceUid, valveComponent.ControlName), 10f * valveComponent.Threshold);

            var (mixedA, mixedB) = server.System<KsGasThermoSystem>().MixtureVanDerWaals(source);
            var temperature = KsThrottling.ThrottledTemperature(mixedA, mixedB, MolarHeatCapacity(source), Atmospherics.T20C, source.Pressure, destination.Pressure);

            AssertHeatGained(source, destination, tile, temperature - Atmospherics.T20C, () => UpdateDevice(testMap, deviceUid));
        });
    }

    /// <summary>
    ///     Liquid crosses a pressure controlled valve by the orifice law, as far as the valve is open, rather than in
    ///         proportion to the gas.
    /// </summary>
    [Test]
    public async Task APressureControlledValvePassesLiquidAsFarAsItIsOpen([Values(0.1f, 1f)] float opening)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var valveUid = await SpawnDevice(testMap, "PressureControlledValve");

        await server.WaitAssertion(() =>
        {
            var valveComponent = server.EntMan.GetComponent<PressureControlledValveComponent>(valveUid);
            var inlet = NodeAir(valveUid, valveComponent.InletName);
            var outlet = NodeAir(valveUid, valveComponent.OutletName);
            FillWithGas(inlet, 10f * Atmospherics.OneAtmosphere);
            FillWithGas(outlet, Atmospherics.OneAtmosphere);
            const float units = 1000f;
            inlet.Fluid = new KsFluidMixture();
            inlet.Fluid.AddLiquid(WaterKey, units);

            // Slowed down until the gas it moves barely changes the pressure that drives the liquid.
            valveComponent.MaxTransferRate = 1f / server.System<AtmosphereSystem>().PumpSpeedup();
            valveComponent.Gain = 1f;
            FillWithGas(NodeAir(valveUid, valveComponent.ControlName), outlet.Pressure + valveComponent.Threshold + opening);

            var expected = valveComponent.KsLiquidConductance * opening * MathF.Sqrt(inlet.Pressure - outlet.Pressure) * UpdateSeconds;
            Assert.That(expected, Is.LessThan(0.5f * units), "precondition: the inlet doesn't run dry");

            UpdateDevice(testMap, valveUid);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Water(outlet), Is.EqualTo(expected).Within(2f).Percent, "Liquid didn't cross by the orifice law.");
                Assert.That(Water(inlet) + Water(outlet), Is.EqualTo(units).Within(0.01f), "The valve made or destroyed liquid.");
            }
        });
    }

    /// <summary>
    ///     Runs <paramref name="update"/> and checks that what it moved gained <paramref name="temperatureChange"/> kelvin's worth
    ///         of heat, wherever that heat went.
    /// </summary>
    private void AssertHeatGained(GasMixture source, GasMixture destination, GasMixture tile, float temperatureChange, Action update)
    {
        Assert.That(MathF.Abs(temperatureChange), Is.GreaterThan(1f), "precondition: enough of a change to tell");
        var sourceMoles = source.TotalMoles;
        var molarHeatCapacity = MolarHeatCapacity(source);
        var before = Heat();

        update();

        var moved = sourceMoles - source.TotalMoles;
        Assert.That(moved, Is.GreaterThan(0f), "The device moved nothing, so this proves nothing.");
        Assert.That(Heat() - before, Is.EqualTo(moved * molarHeatCapacity * temperatureChange).Within(2f).Percent,
            "The device made or destroyed heat, or moved gas for free.");

        double Heat()
        {
            var heat = Energy(source) + Energy(destination);
            return ReferenceEquals(tile, source) || ReferenceEquals(tile, destination) ? heat : heat + Energy(tile);
        }
    }

    private double Energy(GasMixture air)
    {
        return (double)Pair.Server.System<AtmosphereSystem>().GetHeatCapacity(air, applyScaling: false) * air.Temperature;
    }

    private float MolarHeatCapacity(GasMixture air)
    {
        return Pair.Server.System<AtmosphereSystem>().GetHeatCapacity(air, applyScaling: false) / air.TotalMoles;
    }

    private static void FillWithGas(GasMixture air, float pressure)
    {
        air.Clear();
        air.Temperature = Atmospherics.T20C;
        air.SetMoles(MovedGas, pressure * air.Volume / (Atmospherics.R * air.Temperature));
    }
}
