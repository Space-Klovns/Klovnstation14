#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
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
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Breathing from an internals tank carries the tank's unlinked vapor into the lungs as reagents, while its liquid and
///         solid stay in the tank.
/// </summary>
[TestOf(typeof(LungSystem))]
public sealed class KsInternalsVaporTests : GameTest
{
    private static readonly ProtoId<ReagentPrototype> EthanolReagent = "Ethanol";
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly EntProtoId BreathMaskPrototype = "ClothingMaskBreath";
    private static readonly EntProtoId OxygenTankPrototype = "OxygenTankFilled";

    [Test]
    public async Task InternalTankVaporReachesTheLungs()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var properties = entMan.System<KsFluidmosPropertiesSystem>();
            var solutionSystem = entMan.System<SharedSolutionContainerSystem>();
            var bodySystem = entMan.System<BodySystem>();
            var respiratorSystem = entMan.System<RespiratorSystem>();
            var internalsSystem = entMan.System<InternalsSystem>();

            Assert.That(properties.TryGetProperties(EthanolReagent, out var ethanol), "Ethanol has no Fluidmos properties.");

            var human = entMan.SpawnEntity(HumanPrototype, testMap.GridCoords);
            var internals = entMan.GetComponent<InternalsComponent>(human);
            var mask = entMan.SpawnEntity(BreathMaskPrototype, testMap.GridCoords);
            var tankUid = entMan.SpawnEntity(OxygenTankPrototype, testMap.GridCoords);
            var tank = entMan.GetComponent<GasTankComponent>(tankUid);

            tank.ReleasePressure = Atmospherics.OneAtmosphere;
            tank.Air.Temperature = Atmospherics.T20C;
            tank.Air.Fluid = new KsFluidMixture();
            tank.Air.Fluid.AddLiquid(new KsFluidReagentKey(WaterReagent, null), 20f);
            tank.Air.Fluid.SetAmount(
                new KsFluidReagentKey(EthanolReagent, null),
                new KsFluidAmount(0f, 0f, 20f * ethanol!.MolesPerUnit));

            internalsSystem.ConnectBreathTool((human, internals), mask);
            Assert.That(internalsSystem.TryConnectTank((human, internals), tankUid), "Could not connect the tank.");
            Assert.That(internalsSystem.AreInternalsWorking(human), "Internals are not working.");

            var body = entMan.GetComponent<BodyComponent>(human);
            Assert.That(bodySystem.TryGetOrgansWithComponent<LungComponent>((human, body), out var lungs), "The human has no lungs.");

            // Stop the lungs from metabolizing the ethanol before the assertions can read it.
            foreach (var lung in lungs)
                entMan.RemoveComponent<MetabolizerComponent>(lung.Owner);

            respiratorSystem.Inhale(human);

            Assert.That(lungs.Any(lung =>
                    solutionSystem.TryGetSolution(lung.Owner, lung.Comp.SolutionName, out _, out var solution) &&
                    solution.GetTotalPrototypeQuantity(EthanolReagent) > FixedPoint2.Zero),
                "The tank's vapor did not reach a lung's solution.");

            Assert.That(lungs.All(lung =>
                    !solutionSystem.TryGetSolution(lung.Owner, lung.Comp.SolutionName, out _, out var solution) ||
                    solution.GetTotalPrototypeQuantity(WaterReagent) == FixedPoint2.Zero),
                "The tank's liquid reached a lung's solution.");

            Assert.That(tank.Air.Fluid!.LiquidUnits, Is.EqualTo(20f).Within(0.001f), "The tank lost liquid to a breath.");
        });
    }
}
