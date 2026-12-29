#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Fluidmos.Devices;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Portable;
using Content.Server.Examine;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Reagents drawn off a device's mixture into a held container, and the examine text that counts them.
/// </summary>
[TestOf(typeof(KsReagentTapSystem))]
public sealed class KsReagentTapTests : KsFluidmosDeviceTestBase
{
    private static readonly ProtoId<ReagentPrototype> BloodReagent = "Blood";
    private static readonly EntProtoId PortableScrubberPrototype = "PortableScrubber";
    private static readonly EntProtoId UserPrototype = "MobHuman";
    private static readonly EntProtoId WelderPrototype = "Welder";
    private readonly EntProtoId _containerPrototype = "KsTestTapContainer";

    private const float TransferAmount = 12f;
    private const float ContainerVolume = 30f;
    private const float Temperature = 350f;
    private const float IceUnits = 5f;
    private const float TritiumMoles = 1f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestTapContainer
  components:
  - type: Item
  - type: Solution
    id: tapped
    solution:
      maxVol: 30
  - type: RefillableSolution
    solution: tapped
  - type: SolutionTransfer
    transferAmount: 12

- type: entity
  parent: KsTestTapContainer
  id: KsTestTapSealedContainer
  components:
  - type: Openable

- type: entity
  parent: KsTestTapContainer
  id: KsTestTapSafetyContainer
  components:
  - type: ItemToggle
  - type: SpraySafety
";

    private static readonly KsFluidReagentKey BloodKey =
        KsFluidReagentKey.From(new ReagentId(BloodReagent, new List<ReagentData> { new DnaData { DNA = "TAPPED" } }));

    private sealed record Scene(TestMapData TestMap, Entity<KsReagentTapComponent> Tap, EntityUid UserUid, EntityUid ContainerUid, GasMixture Mixture);

    /// <summary>
    ///     Liquid, vapor and a linked gas come out in proportion and with their data; ice and a gas that is no reagent's vapor
    ///         stay. No matter or energy is lost, with air around to take the latent heat or without.
    /// </summary>
    [Test]
    public async Task DrawsEveryFormAndLosesNothing([Values] bool air)
    {
        var scene = await CreateScene(_containerPrototype);
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            var tapSystem = server.System<KsReagentTapSystem>();
            var atmosphereSystem = server.System<AtmosphereSystem>();
            var propertiesSystem = server.System<KsFluidmosPropertiesSystem>();
            Fill(scene.Mixture);
            var tileAir = atmosphereSystem.GetContainingMixture(scene.Tap.Owner, excite: true)!;
            if (!air)
                tileAir.Clear();

            var available = tapSystem.GetAvailableUnits(scene.Tap, scene.Mixture);
            Assert.That(available, Is.EqualTo(40f).Within(0.01f), "The tap miscounts what can be drawn.");
            Assert.That(server.System<ExamineSystem>().GetExamineText(scene.Tap.Owner, scene.UserUid).ToMarkup(),
                Does.Contain(server.ResolveDependency<Robust.Shared.Localization.ILocalizationManager>().GetString("ks-reagent-tap-examine", ("units", available))),
                "Examining the device doesn't tell how much can be drawn.");

            var energyBefore = Energy(scene.Mixture) + Energy(tileAir);
            Use(scene);

            var solution = Contents(scene.ContainerUid);
            var share = TransferAmount / 40f;
            var ethanolUnits = scene.Mixture.Fluid!.Reagents.TryGetAmount(EthanolKey, out var ethanol)
                ? ethanol.Vapor / propertiesSystem.GetMolesPerUnit(EthanolReagent)
                : 0f;
            using (Assert.EnterMultipleScope())
            {
                Assert.That((float)solution.Volume, Is.EqualTo(TransferAmount).Within(0.001f), "The container didn't get its transfer amount.");
                Assert.That((float)solution.GetReagentQuantity(BloodKey.ToReagentId()), Is.EqualTo(20f * share).Within(0.02f), "Blood lost its data, or isn't in proportion.");
                Assert.That((float)solution.GetTotalPrototypeQuantity(EthanolReagent), Is.EqualTo(10f * share).Within(0.02f));
                Assert.That((float)solution.GetTotalPrototypeQuantity(WaterReagent), Is.EqualTo(10f * share).Within(0.02f));

                Assert.That((float)solution.GetTotalPrototypeQuantity(BloodReagent) + scene.Mixture.Fluid.LiquidUnits, Is.EqualTo(20f).Within(0.001f), "Liquid was lost.");
                Assert.That((float)solution.GetTotalPrototypeQuantity(EthanolReagent) + ethanolUnits, Is.EqualTo(10f).Within(0.001f), "Vapor was lost.");
                Assert.That((float)solution.GetTotalPrototypeQuantity(WaterReagent) + EvaporatedWater(scene.Mixture), Is.EqualTo(10f).Within(0.001f), "Gas was lost.");
                Assert.That(scene.Mixture.Fluid.SolidUnits, Is.EqualTo(IceUnits), "The tap drew ice.");
                Assert.That(scene.Mixture.GetMoles(Gas.Tritium), Is.EqualTo(TritiumMoles), "The tap drew a gas that is no reagent.");
            }

            var latentHeat = Latent(WaterReagent) + Latent(EthanolReagent);
            var gained = Energy(scene.Mixture) + Energy(tileAir) + solution.GetHeatCapacity(server.ProtoMan) * solution.Temperature - energyBefore;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(gained, Is.EqualTo(latentHeat).Within(1f).Percent, "Condensing didn't give off its latent heat.");
                Assert.That(scene.Mixture.Temperature, Is.EqualTo(Temperature), "Drawing changed the mixture's temperature.");
                if (air)
                    Assert.That(solution.Temperature, Is.EqualTo(Temperature).Within(10f), "The heat went into the container, with air there to take it.");
            }

            return;

            float Energy(GasMixture mixture)
            {
                return atmosphereSystem.GetHeatCapacity(mixture, applyScaling: false) * mixture.Temperature;
            }

            float Latent(ProtoId<ReagentPrototype> reagent)
            {
                Assert.That(propertiesSystem.TryGetProperties(reagent, out var properties));
                return properties!.LatentHeat * (float)solution.GetTotalPrototypeQuantity(reagent);
            }
        });
    }

    /// <summary>
    ///     A gas that holds less heat than its liquid takes more than its latent heat to condense once it is hot enough. Air
    ///         this thin has none to give, and would end up with energy from nowhere.
    /// </summary>
    [Test]
    public async Task VeryHotVaporTakesNoHeatFromThinAir()
    {
        var scene = await CreateScene(_containerPrototype);
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            var propertiesSystem = server.System<KsFluidmosPropertiesSystem>();
            var properties = propertiesSystem.ByGas.FirstOrDefault(gas => gas != null && gas.VaporHeatCapacityPerUnit < gas.SpecificHeat);
            Assert.That(properties, Is.Not.Null, "precondition: a gas that holds less heat than its liquid");
            var hot = 1.5f * properties!.LatentHeat / (properties.SpecificHeat - properties.VaporHeatCapacityPerUnit);
            Assert.That(hot, Is.LessThan(Atmospherics.Tmax), $"precondition: {properties.Id} can get that hot");
            scene.Mixture.Clear();
            scene.Mixture.Temperature = hot;
            scene.Mixture.SetMoles(properties.GasIndex, 40f * properties.MolesPerUnit);

            var tileAir = server.System<AtmosphereSystem>().GetContainingMixture(scene.Tap.Owner, excite: true)!;
            tileAir.Clear();
            tileAir.Temperature = Atmospherics.T20C;
            tileAir.SetMoles(Gas.Nitrogen, 0.001f);

            Use(scene);

            var solution = Contents(scene.ContainerUid);
            using (Assert.EnterMultipleScope())
            {
                Assert.That((float)solution.Volume, Is.EqualTo(TransferAmount).Within(0.001f));
                Assert.That(solution.Temperature, Is.LessThan(hot).And.GreaterThan(0f), "The solution didn't give the heat that condensing took.");
                Assert.That(tileAir.Temperature, Is.EqualTo(Atmospherics.T20C).Within(0.01f), "Air gave heat it doesn't have.");
            }
        });
    }

    /// <summary>
    ///     A container is filled to the brim and no further, and what is left goes to the next one, down to nothing.
    /// </summary>
    [Test]
    public async Task FillsToTheBrimAndRunsDry()
    {
        var scene = await CreateScene(_containerPrototype);
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            Fill(scene.Mixture);
            for (var i = 0; i < 5; i++)
                Use(scene);

            Assert.That((float)Contents(scene.ContainerUid).Volume, Is.EqualTo(ContainerVolume), "The container isn't full.");

            var secondUid = server.EntMan.SpawnEntity(_containerPrototype, TileCentre(scene.TestMap));
            for (var i = 0; i < 5; i++)
                Use(scene with { ContainerUid = secondUid });

            using (Assert.EnterMultipleScope())
            {
                Assert.That((float)Contents(secondUid).Volume, Is.EqualTo(40f - ContainerVolume).Within(0.05f), "The device wasn't drawn dry.");
                Assert.That(server.System<KsReagentTapSystem>().GetAvailableUnits(scene.Tap, scene.Mixture), Is.LessThan(0.05f));
            }
        });
    }

    /// <summary>
    ///     A sealed container takes nothing, nor does one that refuses the transfer, as a spray with its safety on does, nor a
    ///         tool that is only refilled from a fuel tank.
    /// </summary>
    [TestCase("KsTestTapSealedContainer")]
    [TestCase("KsTestTapSafetyContainer")]
    public async Task LeavesContainersThatRefuseAndToolsAlone(string containerPrototype)
    {
        var scene = await CreateScene(containerPrototype);
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            Fill(scene.Mixture);
            var welderUid = server.EntMan.SpawnEntity(WelderPrototype, TileCentre(scene.TestMap));
            var solutionContainerSystem = server.System<SharedSolutionContainerSystem>();
            Assert.That(solutionContainerSystem.TryGetRefillableSolution(welderUid, out var fuelEntity, out var fuel), "precondition: a welder has a fuel tank");
            solutionContainerSystem.RemoveAllSolution(fuelEntity!.Value);

            Use(scene);
            Use(scene with { ContainerUid = welderUid });

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Contents(scene.ContainerUid).Volume, Is.EqualTo(FixedPoint2.Zero), "A container that refuses was filled.");
                Assert.That(fuel!.Volume, Is.EqualTo(FixedPoint2.Zero), "A welder was filled from a tap.");
                Assert.That(server.System<KsReagentTapSystem>().GetAvailableUnits(scene.Tap, scene.Mixture), Is.EqualTo(40f).Within(0.01f));
            }
        });
    }

    private async Task<Scene> CreateScene(EntProtoId containerPrototype)
    {
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnDevice(testMap, PortableScrubberPrototype);
        Scene scene = null!;
        await Pair.Server.WaitPost(() =>
        {
            var entityManager = Pair.Server.EntMan;
            scene = new Scene(testMap,
                (deviceUid, entityManager.GetComponent<KsReagentTapComponent>(deviceUid)),
                entityManager.SpawnEntity(UserPrototype, TileCentre(testMap)),
                entityManager.SpawnEntity(containerPrototype, TileCentre(testMap)),
                entityManager.GetComponent<PortableScrubberComponent>(deviceUid).Air);
        });
        return scene;
    }

    /// <summary>
    ///     20u of liquid, 10u of vapor and 10u of a linked gas, with ice and a gas that is no reagent's vapor.
    /// </summary>
    private void Fill(GasMixture mixture)
    {
        var propertiesSystem = Pair.Server.System<KsFluidmosPropertiesSystem>();
        mixture.Clear();
        mixture.Temperature = Temperature;
        mixture.SetMoles(Gas.WaterVapor, 10f * propertiesSystem.GetMolesPerUnit(WaterReagent));
        mixture.SetMoles(Gas.Tritium, TritiumMoles);
        mixture.Fluid = new KsFluidMixture();
        mixture.Fluid.SetAmount(BloodKey, new KsFluidAmount(0f, 20f, 0f));
        mixture.Fluid.SetAmount(WaterKey, new KsFluidAmount(IceUnits, 0f, 0f));
        mixture.Fluid.SetAmount(EthanolKey, new KsFluidAmount(0f, 0f, 10f * propertiesSystem.GetMolesPerUnit(EthanolReagent)));
    }

    private void Use(Scene scene)
    {
        Pair.Server.System<SharedInteractionSystem>()
            .InteractUsing(scene.UserUid, scene.ContainerUid, scene.Tap.Owner, TileCentre(scene.TestMap), checkCanInteract: false, checkCanUse: false);
    }

    private Solution Contents(EntityUid containerUid)
    {
        Assert.That(Pair.Server.System<SharedSolutionContainerSystem>().TryGetRefillableSolution(containerUid, out _, out var solution), "precondition: the container has a solution");
        return solution!;
    }
}
