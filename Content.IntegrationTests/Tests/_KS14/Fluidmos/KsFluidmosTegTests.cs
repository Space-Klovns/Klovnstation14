#nullable enable
using System.Numerics;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.Generation.Teg;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     A thermoelectric generator's circulators run on vapor as they do on gas.
/// </summary>
[TestOf(typeof(TegSystem))]
public sealed class KsFluidmosTegTests : KsFluidmosDeviceTestBase
{
    private static readonly EntProtoId GeneratorPrototype = "TegCenter";
    private static readonly EntProtoId CirculatorPrototype = "TegCirculator";

    private const float SweptUnits = 100f;

    /// <summary>
    ///     A circulator levels the pressures of its two pipes in one update. Here the pressure is all vapor, the inlet's
    ///         liquid is swept along with it, and liquid takes up half the outlet's room.
    /// </summary>
    [Test]
    public async Task CirculatorLevelsVaporAndSweepsLiquid()
    {
        var server = Pair.Server;
        var entityManager = server.EntMan;
        var testMap = await CreateBreathableTestMap();
        var (generatorUid, circulatorUid) = await SpawnGenerator(testMap);

        await server.WaitAssertion(() =>
        {
            var inlet = NodeAir(circulatorUid, "inlet");
            var outlet = NodeAir(circulatorUid, "outlet");
            var vapor = 10f * Atmospherics.OneAtmosphere * inlet.Volume / (Atmospherics.R * Atmospherics.T20C);
            inlet.Temperature = Atmospherics.T20C;
            inlet.Fluid = new KsFluidMixture();
            inlet.Fluid.AddLiquid(WaterKey, SweptUnits);
            inlet.Fluid.SetAmount(EthanolKey, new KsFluidAmount(0f, 0f, vapor));
            outlet.Temperature = Atmospherics.T20C;
            outlet.Fluid = new KsFluidMixture();
            outlet.Fluid.AddLiquid(EthanolKey, 0.5f * outlet.Volume / KsFluidmos.LitersPerUnit);

            UpdateDevice(testMap, generatorUid);

            var moved = outlet.Fluid!.VaporMoles;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(moved, Is.GreaterThan(0f), "The circulator took none of the vapor.");
                Assert.That(outlet.Pressure, Is.EqualTo(inlet.Pressure).Within(1f).Percent, "The circulator didn't level the pressures.");
                Assert.That(Water(outlet), Is.EqualTo(SweptUnits * moved / vapor).Within(0.1f).Percent, "The liquid didn't come along with the vapor.");
                Assert.That(entityManager.GetComponent<TegCirculatorComponent>(circulatorUid).LastMolesTransferred,
                    Is.EqualTo(moved).Within(0.1f).Percent, "The circulator doesn't count the vapor it moved.");
            }
        });
    }

    /// <summary>
    ///     Pressure drives a circulator, and liquid alone has next to none: it stays, and makes no nonsense of the flow.
    /// </summary>
    [Test]
    public async Task CirculatorMovesNoLiquidAlone()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var (generatorUid, circulatorUid) = await SpawnGenerator(testMap);

        await server.WaitAssertion(() =>
        {
            var inlet = NodeAir(circulatorUid, "inlet");
            inlet.Temperature = Atmospherics.T20C;
            inlet.Fluid = new KsFluidMixture();
            inlet.Fluid.AddLiquid(WaterKey, SweptUnits);

            UpdateDevice(testMap, generatorUid);

            Assert.That(Water(inlet), Is.EqualTo(SweptUnits).Within(0.01f));
        });
    }

    /// <summary>
    ///     Out of a big net mostly full of liquid, the share of liquid that comes with the gas is far more than a small outlet
    ///         has room for. It takes what still levels the two.
    /// </summary>
    [Test]
    public async Task CirculatorNeverOverfillsItsOutlet()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var (generatorUid, circulatorUid) = await SpawnGenerator(testMap);

        await server.WaitAssertion(() =>
        {
            var inlet = NodeAir(circulatorUid, "inlet");
            var outlet = NodeAir(circulatorUid, "outlet");
            inlet.Volume = 10f * outlet.Volume;
            // An empty pipe is as cold as space, which the circulator's formula takes for the temperature it will have.
            outlet.Temperature = Atmospherics.T20C;
            inlet.Temperature = Atmospherics.T20C;
            inlet.Fluid = new KsFluidMixture();
            inlet.Fluid.AddLiquid(WaterKey, 0.8f * inlet.Volume / KsFluidmos.LitersPerUnit);
            inlet.SetMoles(Gas.Nitrogen, 10f * Atmospherics.OneAtmosphere * inlet.FreeVolume / (Atmospherics.R * Atmospherics.T20C));

            UpdateDevice(testMap, generatorUid);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Water(outlet), Is.GreaterThan(0f), "The circulator swept no liquid along, so this proves nothing.");
                Assert.That(outlet.Pressure, Is.EqualTo(inlet.Pressure).Within(1f).Percent, "The circulator didn't level the pressures.");
            }
        });
    }

    /// <summary>
    ///     Liquid packed into a pipe presses harder than its gas does, and the circulator levels that too: with only gas in the
    ///         inlet, or liquid as well.
    /// </summary>
    [Test]
    public async Task CirculatorLevelsAgainstAPackedOutlet([Values(0f, 0.8f)] float inletLiquid)
    {
        var testMap = await CreateBreathableTestMap();
        var (generatorUid, circulatorUid) = await SpawnGenerator(testMap);

        await Pair.Server.WaitAssertion(() =>
        {
            var inlet = NodeAir(circulatorUid, "inlet");
            var outlet = NodeAir(circulatorUid, "outlet");
            Pack(outlet, HalfPercentOver, 0f);
            Pack(inlet, inletLiquid, 2f * outlet.Pressure);
            var before = inlet.Pressure;

            UpdateDevice(testMap, generatorUid);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(inlet.Pressure, Is.LessThan(before), "The circulator moved nothing, so this proves nothing.");
                Assert.That(outlet.Pressure, Is.EqualTo(inlet.Pressure).Within(1f).Percent, "The circulator didn't level the pressures.");
            }
        });
    }

    /// <summary>
    ///     The same the other way round: the inlet's pressure is all liquid, with no gas to speak of to work a flow out from.
    /// </summary>
    [Test]
    public async Task CirculatorRelievesAPackedInlet([Values(0f, 1f)] float inletGasPressure)
    {
        var testMap = await CreateBreathableTestMap();
        var (generatorUid, circulatorUid) = await SpawnGenerator(testMap);

        await Pair.Server.WaitAssertion(() =>
        {
            var inlet = NodeAir(circulatorUid, "inlet");
            var outlet = NodeAir(circulatorUid, "outlet");
            Pack(inlet, HalfPercentOver, inletGasPressure);
            Pack(outlet, 0f, Atmospherics.OneAtmosphere);

            const int mostUpdates = 1000;
            for (var i = 0; i < mostUpdates && inlet.Pressure > 1.01f * outlet.Pressure; i++)
                UpdateDevice(testMap, generatorUid);

            Assert.That(outlet.Pressure, Is.EqualTo(inlet.Pressure).Within(1f).Percent, "The circulator didn't level the pressures.");
        });
    }

    [Test]
    public async Task DryCirculatorFlowIsUpstreams([Values(100f, 900f)] float inletTemperature)
    {
        var testMap = await CreateBreathableTestMap();
        var (generatorUid, circulatorUid) = await SpawnGenerator(testMap);

        await Pair.Server.WaitAssertion(() =>
        {
            var inlet = NodeAir(circulatorUid, "inlet");
            var outlet = NodeAir(circulatorUid, "outlet");
            Pack(inlet, 0f, 10f * Atmospherics.OneAtmosphere, inletTemperature);
            Pack(outlet, 0f, Atmospherics.OneAtmosphere);
            var inletMoles = inlet.TotalMoles;
            var outletMoles = outlet.TotalMoles;
            // Upstream's formula, before Fluidmos touched it.
            var upstream = inletMoles - (inletMoles + outletMoles) * outlet.Temperature * inlet.Volume / (inlet.Temperature * outlet.Volume + outlet.Temperature * inlet.Volume);

            UpdateDevice(testMap, generatorUid);

            Assert.That(inletMoles - inlet.TotalMoles, Is.EqualTo(upstream).Within(0.01f).Percent);
        });
    }

    // Of the pipe's volume.
    private const float HalfPercentOver = 1f - KsFluidmos.MinFreeVolumeFraction + 0.005f;

    private static void Pack(GasMixture air, float liquidShare, float gasPressure, float temperature = Atmospherics.T20C)
    {
        air.Clear();
        air.Temperature = temperature;
        if (liquidShare > 0f)
        {
            air.Fluid = new KsFluidMixture();
            air.Fluid.AddLiquid(WaterKey, liquidShare * air.Volume / KsFluidmos.LitersPerUnit);
        }

        air.SetMoles(Gas.Nitrogen, gasPressure * air.FreeVolume / (Atmospherics.R * temperature));
    }

    private async Task<(EntityUid Generator, EntityUid Circulator)> SpawnGenerator(TestMapData testMap)
    {
        var server = Pair.Server;
        var entityManager = server.EntMan;
        var centre = TileCentre(testMap);
        EntityUid generatorUid = default;
        EntityUid circulatorUid = default;

        await server.WaitPost(() =>
        {
            var mapSystem = entityManager.System<SharedMapSystem>();
            for (var y = -1; y <= 1; y++)
                mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, testMap.Tile.GridIndices + new Vector2i(0, y), testMap.Tile.Tile);

            generatorUid = entityManager.SpawnEntity(GeneratorPrototype, centre);
            circulatorUid = SpawnCirculator(Direction.South);
            SpawnCirculator(Direction.North);
            server.System<PowerReceiverSystem>().SetNeedsPower(generatorUid, false);
        });
        await server.WaitRunTicks(10);

        return (generatorUid, circulatorUid);

        // A circulator faces a quarter turn clockwise of the side of the generator it is on.
        EntityUid SpawnCirculator(Direction side)
        {
            var uid = entityManager.SpawnEntity(CirculatorPrototype, centre.Offset(side.ToVec()));
            entityManager.System<SharedTransformSystem>().SetLocalRotation(uid, side.GetClockwise90Degrees().ToAngle());
            return uid;
        }
    }
}
