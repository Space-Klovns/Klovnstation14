#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Systems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Metabolism;
using Robust.Shared.Map;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Breathing from an internals tank carries the tank's unlinked vapor into the body as reagents, while its liquid and
///         solid stay in the tank, and no reagent is created or destroyed on the way.
/// </summary>
[TestOf(typeof(LungSystem))]
public sealed class KsInternalsVaporTests : GameTest
{
    private static readonly ProtoId<ReagentPrototype> EthanolReagent = "Ethanol";
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";
    private static readonly ProtoId<ReagentPrototype> TritiumReagent = "Tritium";
    private static readonly ProtoId<MetabolismStagePrototype> RespirationStage = "Respiration";

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly EntProtoId BreathMaskPrototype = "ClothingMaskBreath";
    private static readonly EntProtoId OxygenTankPrototype = "OxygenTankFilled";

    /// <summary>
    ///     Liquid water a tank holds in these tests, and expects to still hold after any number of breaths.
    /// </summary>
    private const float TankLiquidUnits = 20f;

    private sealed record Breather(
        EntityUid Human,
        Entity<GasTankComponent> Tank,
        List<Entity<LungComponent>> Lungs);

    /// <summary>
    ///     A tank of its usual gas, holding ethanol vapor and <see cref="TankLiquidUnits"/> of liquid water. The vapor is
    ///         <paramref name="vaporFraction"/> of the gas's moles.
    /// </summary>
    private Entity<GasTankComponent> SetUpTank(TestMapData testMap, float vaporFraction, float? releasePressure = null)
    {
        var entMan = Pair.Server.EntMan;
        var properties = entMan.System<KsFluidmosPropertiesSystem>();

        Assert.That(properties.TryGetProperties(EthanolReagent, out _), "Ethanol has no Fluidmos properties.");

        var tankUid = entMan.SpawnEntity(OxygenTankPrototype, testMap.GridCoords);
        var tank = new Entity<GasTankComponent>(tankUid, entMan.GetComponent<GasTankComponent>(tankUid));

        if (releasePressure is { } pressure)
            tank.Comp.ReleasePressure = pressure;

        tank.Comp.Air.Temperature = Atmospherics.T20C;
        tank.Comp.Air.Fluid = new KsFluidMixture();
        tank.Comp.Air.Fluid.AddLiquid(new KsFluidReagentKey(WaterReagent, null), TankLiquidUnits);
        tank.Comp.Air.Fluid.SetAmount(
            new KsFluidReagentKey(EthanolReagent, null),
            new KsFluidAmount(0f, 0f, vaporFraction * tank.Comp.Air.TotalMoles));
        return tank;
    }

    /// <summary>
    ///     A human on internals from <paramref name="tank"/>.
    /// </summary>
    private Breather SetUpBreather(TestMapData testMap, Entity<GasTankComponent> tank)
    {
        var entMan = Pair.Server.EntMan;
        var bodySystem = entMan.System<BodySystem>();
        var internalsSystem = entMan.System<InternalsSystem>();

        var human = entMan.SpawnEntity(HumanPrototype, testMap.GridCoords);
        var internals = entMan.GetComponent<InternalsComponent>(human);
        var mask = entMan.SpawnEntity(BreathMaskPrototype, testMap.GridCoords);

        internalsSystem.ConnectBreathTool((human, internals), mask);
        Assert.That(internalsSystem.TryConnectTank((human, internals), tank.Owner), "Could not connect the tank.");
        Assert.That(internalsSystem.AreInternalsWorking(human), "Internals are not working.");

        var body = entMan.GetComponent<BodyComponent>(human);
        Assert.That(bodySystem.TryGetOrgansWithComponent<LungComponent>((human, body), out var lungs), "The human has no lungs.");
        return new Breather(human, tank, lungs.ToList());
    }

    private float TankEthanolUnits(Breather breather)
    {
        var properties = Pair.Server.System<KsFluidmosPropertiesSystem>();
        var amount = breather.Tank.Comp.Air.Fluid!.TryGetAmount(new KsFluidReagentKey(EthanolReagent, null), out var ethanol)
            ? ethanol.Vapor
            : 0f;
        return amount / properties.GetMolesPerUnit(EthanolReagent);
    }

    private float LungEthanolUnits(Breather breather)
    {
        var solutionSystem = Pair.Server.System<SharedSolutionContainerSystem>();
        var total = FixedPoint2.Zero;
        foreach (var lung in breather.Lungs)
        {
            if (solutionSystem.TryGetSolution(lung.Owner, lung.Comp.SolutionName, out _, out var solution))
                total += solution.GetTotalPrototypeQuantity(EthanolReagent);
        }

        return (float)total;
    }

    /// <summary>
    ///     Ethanol vapor the lungs hold back for the next breath, in the units it will become.
    /// </summary>
    private float PendingEthanolUnits(Breather breather)
    {
        var entMan = Pair.Server.EntMan;
        var properties = entMan.System<KsFluidmosPropertiesSystem>();
        var total = 0f;
        foreach (var lung in breather.Lungs)
        {
            if (entMan.TryGetComponent(lung.Owner, out KsLungVaporComponent? vapor) &&
                vapor.Pending.TryGetAmount(new KsFluidReagentKey(EthanolReagent, null), out var ethanol))
                total += ethanol.Vapor / properties.GetMolesPerUnit(EthanolReagent);
        }

        return total;
    }

    private float BloodEthanolUnits(Breather breather)
    {
        var solutionSystem = Pair.Server.System<SharedSolutionContainerSystem>();
        return solutionSystem.TryGetSolution(breather.Human, BloodstreamComponent.DefaultBloodSolutionName, out _, out var solution)
            ? (float)solution.GetTotalPrototypeQuantity(EthanolReagent)
            : 0f;
    }

    /// <summary>
    ///     Whatever the breaths do, the ethanol in the tank, the lungs and the blood adds up to what the tank started
    ///         with. A fraction of a 0.01u step is always left over in a breath, and waits in the lung.
    /// </summary>
    [Test]
    [TestCase(0.01f)]
    [TestCase(0.3f)]
    public async Task InternalsBreathsConserveVapor(float vaporFraction)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var respiratorSystem = server.EntMan.System<RespiratorSystem>();
            var breather = SetUpBreather(testMap, SetUpTank(testMap, vaporFraction));
            var before = TankEthanolUnits(breather);
            Assert.That(before, Is.GreaterThan(0f), "The tank has no ethanol vapor.");

            for (var breath = 0; breath < 6; breath++)
            {
                respiratorSystem.Inhale(breather.Human);
                respiratorSystem.Exhale(breather.Human, new GasMixture());

                var after = TankEthanolUnits(breather) + PendingEthanolUnits(breather) + LungEthanolUnits(breather) + BloodEthanolUnits(breather);
                Assert.That(after, Is.EqualTo(before).Within(0.0005f), $"Ethanol was created or destroyed by breath {breath}.");
            }

            Assert.That(breather.Tank.Comp.Air.Fluid!.LiquidUnits, Is.EqualTo(TankLiquidUnits).Within(0.001f), "The tank lost liquid to a breath.");
        });
    }

    /// <summary>
    ///     A breath of vapor is more than a lung passes on in one go. The rest goes to the bloodstream, not the bin, except the
    ///         fraction of a 0.01u step that waits in the lung for the next breath.
    /// </summary>
    [Test]
    public async Task VaporPastTheLungTransferRateReachesTheBlood()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var respiratorSystem = entMan.System<RespiratorSystem>();
            var breather = SetUpBreather(testMap, SetUpTank(testMap, 0.9f, Atmospherics.OneAtmosphere));
            var before = TankEthanolUnits(breather);

            respiratorSystem.Inhale(breather.Human);

            var breathUnits = before - TankEthanolUnits(breather);
            var transferRate = (float)entMan.GetComponent<MetabolizerComponent>(breather.Lungs[0].Owner).Solutions[RespirationStage].TransferRate;
            Assert.That(breathUnits, Is.GreaterThan(transferRate), "The breath is too small to test the lung's transfer rate.");

            respiratorSystem.Exhale(breather.Human, new GasMixture());

            using (Assert.EnterMultipleScope())
            {
                Assert.That(LungEthanolUnits(breather), Is.EqualTo(0f), "The lungs kept vapor after exhaling.");
                Assert.That(BloodEthanolUnits(breather), Is.EqualTo(breathUnits - PendingEthanolUnits(breather)).Within(0.0005f),
                    "Vapor the lungs could not pass on did not all reach the bloodstream.");
            }
        });
    }

    /// <summary>
    ///     A tank with liquid in it gives as much gas per breath as the same tank without: the liquid is not part of what a
    ///         draw divides by.
    /// </summary>
    [Test]
    public async Task LiquidInTheTankDoesNotShortTheBreath()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var gasTankSystem = entMan.System<GasTankSystem>();
            var dryTank = SetUpTank(testMap, 0f);
            dryTank.Comp.Air.Fluid = null;
            var wetTank = SetUpTank(testMap, 0f);

            var dryBreath = gasTankSystem.RemoveAirOutput(dryTank, Atmospherics.BreathVolume);
            var wetBreath = gasTankSystem.RemoveAirOutput(wetTank, Atmospherics.BreathVolume);

            Assert.That(wetBreath.TotalMoles, Is.EqualTo(dryBreath.TotalMoles).Within(dryBreath.TotalMoles * 0.001f),
                "Liquid in the tank shrank the breath's gas.");
        });
    }

    /// <summary>
    ///     A draw from a tank full of liquid delivers the tank's vapor but none of its liquid.
    /// </summary>
    [Test]
    public async Task InternalsDeliverVaporButNoLiquid()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var gasTankSystem = server.EntMan.System<GasTankSystem>();
            var tank = SetUpTank(testMap, 0.3f, Atmospherics.OneAtmosphere);
            Assert.That(tank.Comp.Air.FluidCapable, "Gas tank air cannot hold fluid.");

            var vaporBefore = tank.Comp.Air.Fluid!.VaporMoles;
            var breath = gasTankSystem.RemoveAirOutput(tank, Atmospherics.BreathVolume);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(breath.TotalMoles, Is.GreaterThan(0f), "Internals delivered no gas.");
                Assert.That(breath.Fluid, Is.Not.Null, "Internals delivered no vapor.");
                Assert.That(breath.Fluid!.VaporMoles, Is.GreaterThan(0f), "Internals delivered no vapor.");
                Assert.That(breath.Fluid.LiquidUnits, Is.EqualTo(0f), "Internals delivered liquid.");
                Assert.That(tank.Comp.Air.Fluid!.LiquidUnits, Is.EqualTo(TankLiquidUnits).Within(0.001f), "The tank lost liquid to a breath.");
                Assert.That(tank.Comp.Air.Fluid.VaporMoles, Is.LessThan(vaporBefore), "The tank kept all its vapor.");
            }
        });
    }

    /// <summary>
    ///     A tank so dilute that one breath carries under the 0.01u a solution holds still delivers its vapor: the
    ///         fraction waits in the lung, and the ethanol is conserved all the while.
    /// </summary>
    [Test]
    public async Task DiluteTankDeliversOverManyBreaths()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var respiratorSystem = entMan.System<RespiratorSystem>();
            var gasTankSystem = entMan.System<GasTankSystem>();
            var properties = entMan.System<KsFluidmosPropertiesSystem>();

            // Halve the vapor fraction until a breath carries well under one step, measured on a tank of its own.
            var vaporFraction = 0.01f;
            float breathUnits;
            do
            {
                vaporFraction /= 2f;
                var probeTank = SetUpTank(testMap, vaporFraction);
                var vaporBefore = probeTank.Comp.Air.Fluid!.VaporMoles;
                gasTankSystem.RemoveAirOutput(probeTank, Atmospherics.BreathVolume);
                breathUnits = (vaporBefore - probeTank.Comp.Air.Fluid.VaporMoles) / properties.GetMolesPerUnit(EthanolReagent);
            }
            while (breathUnits > 0.005f && vaporFraction > 1e-9f);

            Assert.That(breathUnits, Is.GreaterThan(0f).And.LessThan(0.01f), "No breath carries a fraction of a step.");

            var breather = SetUpBreather(testMap, SetUpTank(testMap, vaporFraction));
            var before = TankEthanolUnits(breather);

            // Enough breaths to gather several steps, with room to spare.
            var breaths = (int)(0.05f / breathUnits) + 10;
            var delivered = false;
            for (var breath = 0; breath < breaths && !delivered; breath++)
            {
                respiratorSystem.Inhale(breather.Human);
                respiratorSystem.Exhale(breather.Human, new GasMixture());

                var total = TankEthanolUnits(breather) + PendingEthanolUnits(breather) + LungEthanolUnits(breather) + BloodEthanolUnits(breather);
                Assert.That(total, Is.EqualTo(before).Within(before * 0.001f + 1e-6f), $"Ethanol was created or destroyed by breath {breath}.");

                delivered = LungEthanolUnits(breather) + BloodEthanolUnits(breather) > 0f;
            }

            Assert.That(delivered, "A tank too dilute for one breath never delivered its ethanol.");
        });
    }

    /// <summary>
    ///     A breath of unlinked toxic vapor is toxic, though none of it is gas.
    /// </summary>
    [Test]
    public async Task UnlinkedToxicVaporReadsAsToxic()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var properties = entMan.System<KsFluidmosPropertiesSystem>();
            Assert.That(properties.TryGetProperties(TritiumReagent, out _), "Tritium has no Fluidmos properties.");

            var human = entMan.SpawnEntity(HumanPrototype, testMap.GridCoords);
            var air = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C, FluidCapable = true };
            air.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);

            var control = new CanMetabolizeGasEvent(air);
            entMan.EventBus.RaiseLocalEvent(human, ref control);
            Assert.That(control.Handled && !control.Toxic, "The control air reads as toxic.");

            air.Fluid = new KsFluidMixture();
            air.Fluid.SetAmount(new KsFluidReagentKey(TritiumReagent, null), new KsFluidAmount(0f, 0f, 1f));

            var toxic = new CanMetabolizeGasEvent(air);
            entMan.EventBus.RaiseLocalEvent(human, ref toxic);
            Assert.That(toxic.Toxic, "A breath with tritium vapor does not read as toxic.");
        });
    }
}
