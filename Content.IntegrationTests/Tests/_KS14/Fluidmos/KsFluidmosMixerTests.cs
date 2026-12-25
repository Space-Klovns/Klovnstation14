#nullable enable
using Content.Server._KS14.Atmos.Piping.Trinary.Components;
using Content.Server._KS14.Atmos.Piping.Trinary.EntitySystems;
using Content.Server.Atmos.Piping.Trinary.Components;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Gas and molar mixers count the vapor in their inlets as they do gas, and sweep the liquid along. Each runs its own
///         update by hand, so nothing evaporates in the meantime.
/// </summary>
[TestOf(typeof(MolarMixerSystem))]
public sealed class KsFluidmosMixerTests : KsFluidmosDeviceTestBase
{
    private static readonly EntProtoId GasMixerPrototype = "GasMixer";
    private static readonly EntProtoId MolarMixerPrototype = "MolarMixer";

    // Fluid pseudo-moles would make a net of this much liquid look many times fuller than its gas is.
    private const float LiquidUnits = 2000f;

    /// <summary>
    ///     One inlet holds only vapor and liquid, the other only gas: they are mixed by the ratio, and the inlet's liquid
    ///         comes along in the same share as its vapor.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task MixesVaporByTheRatioAndSweepsLiquid(bool molar)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var mixerUid = await SpawnDevice(testMap, molar ? MolarMixerPrototype : GasMixerPrototype);

        await server.WaitAssertion(() =>
        {
            var (inletOne, inletTwo, outlet, concentration) = Enable(mixerUid, molar);
            Assert.That(concentration, Is.InRange(0.01f, 0.99f), "The mixer's default ratio takes from one inlet only.");

            var supply = 10f * Atmospherics.OneAtmosphere * inletOne.Volume / (Atmospherics.R * Atmospherics.T20C);
            FillWithVapor(inletOne, supply);
            inletTwo.Temperature = Atmospherics.T20C;
            inletTwo.SetMoles(Gas.Nitrogen, supply);

            UpdateDevice(testMap, mixerUid);

            var vapor = outlet.Fluid?.VaporMoles ?? 0f;
            var share = vapor / supply;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(vapor, Is.GreaterThan(0f), "The mixer took none of the vapor.");
                Assert.That(vapor / (vapor + outlet.GetMoles(Gas.Nitrogen)), Is.EqualTo(concentration).Within(1f).Percent, "The mix isn't at the ratio.");
                Assert.That(Water(outlet), Is.EqualTo(share * LiquidUnits).Within(1f).Percent, "The liquid didn't come along with the vapor.");
                Assert.That(Water(outlet) + Water(inletOne), Is.EqualTo(LiquidUnits).Within(0.01f).Percent, "The mixer destroyed liquid.");
            }
        });
    }

    /// <summary>
    ///     A molar mixer set to take everything from one inlet moves what that inlet has, even when it is less than the flow
    ///         and the other inlet is empty, and falls silent once it moves nothing.
    /// </summary>
    [TestCase(1f)]
    [TestCase(0f)]
    public async Task MolarMixerPumpsFromOneInletThenStops(float concentration)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var mixerUid = await SpawnDevice(testMap, MolarMixerPrototype);

        await server.WaitAssertion(() =>
        {
            var (inletOne, inletTwo, outlet, _) = Enable(mixerUid, molar: true);
            var mixerComponent = server.EntMan.GetComponent<MolarMixerComponent>(mixerUid);
            var ambientSoundComponent = server.EntMan.GetComponent<AmbientSoundComponent>(mixerUid);
#pragma warning disable RA0002 // The window's message is all that sets it, and that needs a player.
            mixerComponent.InletOneConcentration = concentration;
            mixerComponent.InletTwoConcentration = 1f - concentration;
#pragma warning restore RA0002
            var supply = 0.5f * mixerComponent.TargetMolarFlow;
            var inlet = concentration > 0f ? inletOne : inletTwo;
            inlet.Temperature = Atmospherics.T20C;
            inlet.SetMoles(Gas.Nitrogen, supply);

            UpdateDevice(testMap, mixerUid);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(outlet.GetMoles(Gas.Nitrogen), Is.EqualTo(supply).Within(0.1f).Percent, "The mixer didn't move what its only inlet had.");
                Assert.That(ambientSoundComponent.Enabled, "The mixer is silent while it works.");
            }

            inlet.SetMoles(Gas.Nitrogen, supply);
            outlet.Temperature = Atmospherics.T20C;
            outlet.SetMoles(Gas.Nitrogen, 2f * Atmospherics.MaxOutputPressure * outlet.Volume / (Atmospherics.R * outlet.Temperature));
            UpdateDevice(testMap, mixerUid);
            Assert.That(ambientSoundComponent.Enabled, Is.False, "The mixer hums with its outlet at maximum pressure.");

            outlet.Clear();
            inlet.Clear();
            UpdateDevice(testMap, mixerUid);
            Assert.That(ambientSoundComponent.Enabled, Is.False, "The mixer hums with nothing to move.");
        });
    }

    [Test]
    public async Task GasMixerFallsSilentAtItsTargetPressure()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var mixerUid = await SpawnDevice(testMap, GasMixerPrototype);

        await server.WaitAssertion(() =>
        {
            var (inletOne, inletTwo, outlet, _) = Enable(mixerUid, molar: false);
            var ambientSoundComponent = server.EntMan.GetComponent<AmbientSoundComponent>(mixerUid);
            foreach (var inlet in new[] { inletOne, inletTwo })
            {
                inlet.Temperature = Atmospherics.T20C;
                inlet.SetMoles(Gas.Nitrogen, Atmospherics.MaxOutputPressure * inlet.Volume / (Atmospherics.R * inlet.Temperature));
            }

            UpdateDevice(testMap, mixerUid);
            Assert.That(ambientSoundComponent.Enabled, "The mixer is silent while it works.");

            outlet.Temperature = Atmospherics.T20C;
            outlet.SetMoles(Gas.Nitrogen, 2f * Atmospherics.MaxOutputPressure * outlet.Volume / (Atmospherics.R * outlet.Temperature));
            UpdateDevice(testMap, mixerUid);
            Assert.That(ambientSoundComponent.Enabled, Is.False, "The mixer hums with its outlet at the target pressure.");
        });
    }

    private static void FillWithVapor(GasMixture air, float vaporMoles)
    {
        air.Clear();
        air.Temperature = Atmospherics.T20C;
        air.Fluid = new KsFluidMixture();
        air.Fluid.AddLiquid(WaterKey, LiquidUnits);
        air.Fluid.SetAmount(EthanolKey, new KsFluidAmount(0f, 0f, vaporMoles));
    }

    /// <summary>
    ///     Turns a mixer on, and finds its pipes and the share it takes from inlet one.
    /// </summary>
    private (GasMixture InletOne, GasMixture InletTwo, GasMixture Outlet, float Concentration) Enable(EntityUid mixerUid, bool molar)
    {
        var entityManager = Pair.Server.EntMan;
#pragma warning disable RA0002 // The window's message is all that sets it, and that needs a player.
        if (molar)
        {
            var molarMixerComponent = entityManager.GetComponent<MolarMixerComponent>(mixerUid);
            molarMixerComponent.Enabled = true;
            return (NodeAir(mixerUid, molarMixerComponent.InletOneName), NodeAir(mixerUid, molarMixerComponent.InletTwoName),
                NodeAir(mixerUid, molarMixerComponent.OutletName), molarMixerComponent.InletOneConcentration);
        }

        var gasMixerComponent = entityManager.GetComponent<GasMixerComponent>(mixerUid);
        gasMixerComponent.Enabled = true;
#pragma warning restore RA0002
        return (NodeAir(mixerUid, gasMixerComponent.InletOneName), NodeAir(mixerUid, gasMixerComponent.InletTwoName),
            NodeAir(mixerUid, gasMixerComponent.OutletName), gasMixerComponent.InletOneConcentration);
    }
}
