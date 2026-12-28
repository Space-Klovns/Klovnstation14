#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Body;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Breathing the vapor in a room's air: a real dose of it, all of it out of the air.
/// </summary>
[TestOf(typeof(RespiratorSystem))]
public sealed class KsTileVaporBreathingTests : KsTileVaporTestBase
{
    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly EntProtoId BreathMaskPrototype = "ClothingMaskBreath";
    private static readonly EntProtoId OxygenTankPrototype = "OxygenTankFilled";
    private static readonly Vector2i Middle = new(2, 2);

    /// <summary>
    ///     Share of its reagents that smoke gives whoever stands in it every second: all of them over the ten seconds that
    ///         devices' smoke used to last. Fumes were tuned to match.
    /// </summary>
    private const float SmokeShare = 0.1f;

    /// <summary>Units of ethanol in a tile thick with it: what a puff of devices' smoke had per tile.</summary>
    private const float ThickUnits = 5f;

    private float MolesPerUnit => Pair.Server.System<KsFluidmosPropertiesSystem>().GetMolesPerUnit(Ethanol.Prototype);

    private EntityUid SpawnHuman(EntityUid gridUid)
    {
        return Pair.Server.EntMan.SpawnEntity(HumanPrototype, new EntityCoordinates(gridUid, 2.5f, 2.5f));
    }

    /// <summary>
    ///     Units of ethanol in somebody's blood and lungs.
    /// </summary>
    private float BreathedIn(EntityUid humanUid)
    {
        var entityManager = Pair.Server.EntMan;
        var solutionSystem = entityManager.System<SharedSolutionContainerSystem>();
        var units = solutionSystem.TryGetSolution(humanUid, BloodstreamComponent.DefaultBloodSolutionName, out _, out var blood)
            ? (float)blood.GetTotalPrototypeQuantity(Ethanol.Prototype)
            : 0f;

        Assert.That(entityManager.System<BodySystem>().TryGetOrgansWithComponent<LungComponent>((humanUid, null), out var lungs), "The human has no lungs.");
        foreach (var lung in lungs)
        {
            if (solutionSystem.TryGetSolution(lung.Owner, lung.Comp.SolutionName, out _, out var solution))
                units += (float)solution.GetTotalPrototypeQuantity(Ethanol.Prototype);

            if (entityManager.TryGetComponent(lung.Owner, out KsLungVaporComponent? vaporComponent) && vaporComponent.Pending.TryGetAmount(Ethanol, out var pending))
                units += pending.Vapor / MolesPerUnit;
        }

        return units;
    }

    [Test]
    public async Task ABreathOfThickFumesGivesAsMuchAsSmokeDid()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var humanUid = SpawnHuman(room.Owner);
            var respiratorComponent = Pair.Server.EntMan.GetComponent<RespiratorComponent>(humanUid);
            Add(room, Middle, Ethanol, ThickUnits * MolesPerUnit);
            var gasBefore = Air(room, Middle).TotalMoles;

            Pair.Server.System<RespiratorSystem>().Inhale(humanUid);

            // Breathing in and out take an update each.
            var secondsPerBreath = 2f * (float)respiratorComponent.AdjustedUpdateInterval.TotalSeconds;
            var breathed = BreathedIn(humanUid);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(breathed / secondsPerBreath, Is.EqualTo(ThickUnits * SmokeShare).Within(10).Percent,
                    "Fumes work at another pace than smoke: RespiratorSystem.cs Inhale lost its call to KsBreatheInVapor, or the multiplier changed.");
                Assert.That(Moles(Air(room, Middle), Ethanol) / MolesPerUnit + breathed, Is.EqualTo(ThickUnits).Within(0.001f), "What was breathed in did not leave the air.");
                Assert.That(gasBefore - Air(room, Middle).TotalMoles, Is.EqualTo(gasBefore * respiratorComponent.BreathVolume / Atmospherics.CellVolume).Within(2).Percent,
                    "The breath took more gas as well.");
            }
        });
    }

    /// <summary>
    ///     Breath after breath of a cloud gives less, as the air runs out of it.
    /// </summary>
    [Test]
    public async Task BreathingUsesTheCloudUp()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var humanUid = SpawnHuman(room.Owner);
            Add(room, Middle, Ethanol, ThickUnits * MolesPerUnit);
            var respiratorSystem = Pair.Server.System<RespiratorSystem>();
            for (var i = 0; i < 6; i++)
            {
                respiratorSystem.Inhale(humanUid);
                respiratorSystem.Exhale(humanUid, new GasMixture());
            }

            var left = Moles(Air(room, Middle), Ethanol) / MolesPerUnit;
            Assert.That(left, Is.LessThan(ThickUnits * 0.1f), "Six breaths barely thinned the cloud.");
            Assert.That(left + BreathedIn(humanUid), Is.EqualTo(ThickUnits).Within(0.001f), "Breathing made or lost ethanol.");
        });
    }

    /// <summary>
    ///     A tank gives its vapor in proportion to its gas, whatever the multiplier for the air around one.
    /// </summary>
    [Test]
    public async Task ATankIsLeftOutOfTheMultiplier([Values] bool multiplied)
    {
        if (!multiplied)
            await OverrideCVar(Side.Server, KsCCVars.AtmosVaporBreathMultiplier, 0f);

        var server = Pair.Server;
        var room = await CreateRoom();
        await server.WaitAssertion(() =>
        {
            var humanUid = SpawnHuman(room.Owner);
            Add(room, Middle, Ethanol, ThickUnits * MolesPerUnit);
            var coordinates = new EntityCoordinates(room.Owner, 2.5f, 2.5f);
            var internalsSystem = server.System<InternalsSystem>();
            var internalsComponent = server.EntMan.GetComponent<InternalsComponent>(humanUid);
            internalsSystem.ConnectBreathTool((humanUid, internalsComponent), server.EntMan.SpawnEntity(BreathMaskPrototype, coordinates));
            var tankUid = server.EntMan.SpawnEntity(OxygenTankPrototype, coordinates);
            var tankAir = server.EntMan.GetComponent<GasTankComponent>(tankUid).Air;
            var benzene = new KsFluidMixture();
            benzene.SetAmount(Benzene, new KsFluidAmount(0f, 0f, tankAir.TotalMoles * 0.5f));
            tankAir.KsTryAddFluid(benzene);
            Assert.That(internalsSystem.TryConnectTank((humanUid, internalsComponent), tankUid), "Could not connect the tank.");

            server.System<RespiratorSystem>().Inhale(humanUid);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(BreathedIn(humanUid), Is.Zero, "Internals let the room's vapor through.");
                Assert.That(Moles(tankAir, Benzene) / tankAir.TotalMoles, Is.EqualTo(0.5f).Within(0.01).Percent, "The tank gave its vapor at another rate than its gas.");
            }
        });
    }
}
