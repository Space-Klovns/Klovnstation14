#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     The sums that size a transfer from a pressure see what <see cref="GasMixture.Pressure"/> does: unlinked vapor
///         pushes as gas does, and liquid pushes nothing but leaves the gas less room. So gates and valves stop where they
///         aim to with either in the pipe.
/// </summary>
[TestOf(typeof(SharedAtmosphereSystem))]
public sealed class KsFluidPressureTransferTests : GameTest
{
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";
    private static readonly ProtoId<ReagentPrototype> EthanolReagent = "Ethanol";

    private const float PipeVolume = 200f;

    // Fills half the pipe.
    private const float HalfFull = 0.5f * PipeVolume / KsFluidmos.LitersPerUnit;

    private static GasMixture MakeMixture(float gasMoles, float vaporMoles, float waterUnits, float temperature = Atmospherics.T20C)
    {
        var mixture = new GasMixture(PipeVolume) { Temperature = temperature, FluidCapable = true };
        mixture.AdjustMoles(Gas.Nitrogen, gasMoles);
        mixture.Fluid = new KsFluidMixture();
        mixture.Fluid.SetAmount(new KsFluidReagentKey(WaterReagent, null), new KsFluidAmount(0f, waterUnits, 0f));
        mixture.Fluid.SetAmount(new KsFluidReagentKey(EthanolReagent, null), new KsFluidAmount(0f, 0f, vaporMoles));
        return mixture;
    }

    /// <summary>
    ///     Moving what equalising two pipes asks for levels them, wherever the liquid is and whatever makes the pressure.
    /// </summary>
    [TestCase(20f, 0f, 0f, HalfFull)]
    [TestCase(20f, 0f, HalfFull, 0f)]
    [TestCase(1f, 19f, 0f, 0f)]
    public async Task EqualisingTransferLevelsPressure(float inletGas, float inletVapor, float inletWater, float outletWater)
    {
        var server = Pair.Server;
        var atmosphereSystem = server.System<AtmosphereSystem>();

        await server.WaitAssertion(() =>
        {
            const float inletTemperature = 400f;
            var inlet = MakeMixture(inletGas, inletVapor, inletWater, inletTemperature);
            var outlet = MakeMixture(gasMoles: 10f, vaporMoles: 0f, outletWater);
            Assert.That(inlet.Pressure, Is.GreaterThan(outlet.Pressure));

            var moles = atmosphereSystem.MolesToEqualizePressure(inlet, outlet);
            atmosphereSystem.Merge(outlet, inlet.Remove(moles, includeLiquid: false));

            Assert.That(outlet.Pressure, Is.EqualTo(inlet.Pressure).Within(1f).Percent, "The transfer didn't level the two pipes.");
        });
    }

    /// <summary>
    ///     Relieving a pipe to a threshold lands on it.
    /// </summary>
    [TestCase(0f, 20f, 0f)]
    [TestCase(20f, 0f, HalfFull)]
    public async Task RelievingTransferReachesTheThreshold(float gas, float vapor, float water)
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var mixture = MakeMixture(gas, vapor, water);
            var threshold = 0.5f * mixture.Pressure;

            mixture.Remove(SharedAtmosphereSystem.MolesToPressureThreshold(mixture, threshold), includeLiquid: false);

            Assert.That(mixture.Pressure, Is.EqualTo(threshold).Within(0.1f).Percent, "The transfer missed the threshold.");
        });
    }

    /// <summary>
    ///     A transfer limited by its outlet's highest pressure reaches it and stops there.
    /// </summary>
    [TestCase(1f, 19f, 0f)]
    [TestCase(0f, 20f, 0f)]
    [TestCase(20f, 0f, HalfFull)]
    public async Task LimitedTransferStopsAtTheHighestPressure(float inletGas, float inletVapor, float outletWater)
    {
        var server = Pair.Server;

        await server.WaitAssertion(() =>
        {
            var inlet = MakeMixture(inletGas, inletVapor, waterUnits: 0f);
            var outlet = MakeMixture(gasMoles: 10f, vaporMoles: 0f, outletWater);
            var highest = 1.2f * outlet.Pressure;

            var passed = inlet.RemoveRatio(server.System<AtmosphereSystem>().FractionToMaxPressure(inlet, outlet, highest));
            server.System<AtmosphereSystem>().Merge(outlet, passed);

            Assert.That(outlet.Pressure, Is.EqualTo(highest).Within(0.1f).Percent, "The transfer didn't stop at the outlet's highest pressure.");
        });
    }
}
