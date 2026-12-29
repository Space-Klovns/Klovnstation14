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
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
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
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";
    private static readonly Vector2i Middle = new(2, 2);

    /// <summary>
    ///     Share of its reagents that smoke gives whoever stands in it every second: all of them over the ten seconds that
    ///         devices' smoke used to last. Fumes were tuned to match.
    /// </summary>
    private const float SmokeShare = 0.1f;

    /// <summary>Units of ethanol in a tile thick with it: what a puff of devices' smoke had per tile.</summary>
    private const float ThickUnits = 5f;

    /// <summary>Units of ethanol in a tile so thick with it that lungs can't hold a breath of it: a broken tank's, say.</summary>
    private const float ChokingUnits = 1000f;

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

    private Entity<SolutionComponent> Blood(EntityUid humanUid)
    {
        Assert.That(Pair.Server.System<SharedSolutionContainerSystem>().TryGetSolution(humanUid, BloodstreamComponent.DefaultBloodSolutionName, out var blood));
        return blood!.Value;
    }

    /// <summary>
    ///     Fills somebody's blood up to <paramref name="room"/> units short of its most.
    /// </summary>
    private void FillBlood(EntityUid humanUid, float room)
    {
        var blood = Blood(humanUid);
        var quantity = blood.Comp.Solution.AvailableVolume - FixedPoint2.New(room);
        Assert.That(Pair.Server.System<SharedSolutionContainerSystem>().TryAddReagent(blood, WaterReagent.Id, quantity), "Could not fill the blood.");
    }

    /// <summary>
    ///     Puts a tank and mask on somebody.
    /// </summary>
    private GasMixture ConnectTank(EntityUid humanUid, EntityUid gridUid)
    {
        var server = Pair.Server;
        var coordinates = new EntityCoordinates(gridUid, 2.5f, 2.5f);
        var internalsSystem = server.System<InternalsSystem>();
        var internalsComponent = server.EntMan.GetComponent<InternalsComponent>(humanUid);
        internalsSystem.ConnectBreathTool((humanUid, internalsComponent), server.EntMan.SpawnEntity(BreathMaskPrototype, coordinates));
        var tankUid = server.EntMan.SpawnEntity(OxygenTankPrototype, coordinates);
        Assert.That(internalsSystem.TryConnectTank((humanUid, internalsComponent), tankUid), "Could not connect the tank.");
        return server.EntMan.GetComponent<GasTankComponent>(tankUid).Air;
    }

    [Test]
    public async Task ABreathOfThickFumesGivesAsMuchAsSmokeDid()
    {
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporBreathMultiplier, 2000f);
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
    ///     A breath's plain share of thin vapor is less than vapor is ever moved in, which mustn't keep it from being breathed.
    /// </summary>
    [Test]
    public async Task ThinVaporIsBreathedToo()
    {
        const float thinUnits = 0.01f;
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporBreathMultiplier, 2000f);
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var humanUid = SpawnHuman(room.Owner);
            Add(room, Middle, Ethanol, thinUnits * MolesPerUnit);
            Pair.Server.System<RespiratorSystem>().Inhale(humanUid);
            Assert.That(BreathedIn(humanUid), Is.GreaterThan(thinUnits * 0.1f), "Nobody breathes in thin vapor.");
        });
    }

    [Test]
    public async Task AMultiplierThatIsNoNumberIsIgnored([Values(float.NaN, float.PositiveInfinity)] float multiplier)
    {
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporBreathMultiplier, multiplier);
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var humanUid = SpawnHuman(room.Owner);
            Add(room, Middle, Ethanol, ThickUnits * MolesPerUnit);
            Pair.Server.System<RespiratorSystem>().Inhale(humanUid);
            var breathed = BreathedIn(humanUid);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(breathed, Is.GreaterThan(0f), "Nothing was breathed in.");
                Assert.That(Moles(Air(room, Middle), Ethanol) / MolesPerUnit + breathed, Is.EqualTo(ThickUnits).Within(0.001f), "Breathing spoiled the air.");
            }
        });
    }

    /// <summary>
    ///     Breath after breath of a cloud gives less, as the air runs out of it.
    /// </summary>
    [Test]
    public async Task BreathingUsesTheCloudUp()
    {
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporBreathMultiplier, 2000f);
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var humanUid = SpawnHuman(room.Owner);
            Add(room, Middle, Ethanol, ThickUnits * MolesPerUnit);
            for (var i = 0; i < 6; i++)
            {
                Breathe(humanUid);
            }

            var left = Moles(Air(room, Middle), Ethanol) / MolesPerUnit;
            Assert.That(left, Is.LessThan(ThickUnits * 0.1f), "Six breaths barely thinned the cloud.");
            Assert.That(left + BreathedIn(humanUid), Is.EqualTo(ThickUnits).Within(0.001f), "Breathing made or lost ethanol.");
        });
    }

    /// <summary>
    ///     Vapor takes no more room in the lungs than the breath's oxygen leaves it.
    /// </summary>
    [Test]
    public async Task ChokingFumesLeaveRoomForOxygen()
    {
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporBreathMultiplier, 2000f);
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var clean = SaturationOfABreath();
            Assert.That(clean, Is.GreaterThan(0f), "A clean breath gave no oxygen, so this shows nothing.");
            Add(room, Middle, Ethanol, ChokingUnits * MolesPerUnit);
            Assert.That(SaturationOfABreath(), Is.EqualTo(clean).Within(1).Percent, "Vapor pushed oxygen out of the lungs.");
        });

        float SaturationOfABreath()
        {
            var humanUid = SpawnHuman(room.Owner);
            var respiratorSystem = Pair.Server.System<RespiratorSystem>();
            var respiratorComponent = Pair.Server.EntMan.GetComponent<RespiratorComponent>(humanUid);
            respiratorSystem.UpdateSaturation(humanUid, -respiratorComponent.Saturation);
            var before = respiratorComponent.Saturation;
            respiratorSystem.Inhale(humanUid);
            return respiratorComponent.Saturation - before;
        }
    }

    /// <summary>
    ///     The same for a breath that holds too much however it was drawn, as one of a dense vapor from a tank might.
    /// </summary>
    [Test]
    public async Task LungsTakeInNoMoreVaporThanFitsBesideTheGas()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var humanUid = SpawnHuman(room.Owner);
            Assert.That(Pair.Server.System<BodySystem>().TryGetOrgansWithComponent<LungComponent>((humanUid, null), out var lungs));
            var breath = Air(room, Middle).RemoveVolume(Atmospherics.BreathVolume);
            var gasUnits = breath.TotalMoles * Atmospherics.BreathMolesToReagentMultiplier;
            var vapor = new KsFluidMixture();
            vapor.SetAmount(Ethanol, new KsFluidAmount(0f, 0f, ChokingUnits * MolesPerUnit));
            breath.KsTryAddFluid(vapor);

            var inhaled = Pair.Server.System<LungSystem>().KsInhaleUnlinkedVapor(lungs[0], breath);
            using (Assert.EnterMultipleScope())
            {
                Assert.That((float)(inhaled?.Volume ?? 0), Is.EqualTo(LungVolume(humanUid) - gasUnits).Within(0.05f), "The vapor doesn't fill just the room the gas leaves.");
                Assert.That(BreathedIn(humanUid), Is.EqualTo(ChokingUnits).Within(0.05f), "The rest of the vapor doesn't wait in the lungs.");
            }
        });
    }

    /// <summary>
    ///     What neither lungs nor blood have room for isn't lost, from the air or from a tank.
    /// </summary>
    [Test]
    public async Task BreathingFumesWithoutRoomForThemLosesNone([Values] bool tank, [Values(0f, 1f)] float bloodRoom)
    {
        // Lungs pass a little on by themselves, and overfill the blood by a hair with it.
        const float tolerance = 0.05f;
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporBreathMultiplier, 2000f);
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var humanUid = SpawnHuman(room.Owner);
            FillBlood(humanUid, bloodRoom);
            var source = tank ? ConnectTank(humanUid, room.Owner) : Air(room, Middle);
            var vapor = new KsFluidMixture();
            vapor.SetAmount(Ethanol, new KsFluidAmount(0f, 0f, ChokingUnits * MolesPerUnit));
            source.KsTryAddFluid(vapor);

            for (var i = 0; i < 4; i++)
            {
                Breathe(humanUid);
                Assert.That(Moles(source, Ethanol) / MolesPerUnit + BreathedIn(humanUid), Is.EqualTo(ChokingUnits).Within(tolerance), $"Breath {i} made or lost ethanol.");
            }

            Assert.That(BreathedIn(humanUid), Is.LessThanOrEqualTo(LungVolume(humanUid) + bloodRoom + tolerance), "Somebody drew in more than there is room for.");
        });
    }

    /// <summary>
    ///     What had no room goes to the blood once that has some, with breaths of clean air too.
    /// </summary>
    [Test]
    public async Task WhatWaitsInTheLungsReachesTheBloodLater()
    {
        await OverrideCVar(Side.Server, KsCCVars.AtmosVaporBreathMultiplier, 2000f);
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var humanUid = SpawnHuman(room.Owner);
            FillBlood(humanUid, room: 0f);
            Add(room, Middle, Ethanol, ChokingUnits * MolesPerUnit);
            Breathe(humanUid);
            var waiting = BreathedIn(humanUid);
            Assert.That(waiting, Is.GreaterThan(1f), "Nothing waits in the lungs, so this shows nothing.");

            Air(room, Middle).Fluid = null;
            var blood = Blood(humanUid);
            Pair.Server.System<SharedSolutionContainerSystem>().SplitSolution(blood, FixedPoint2.New(waiting * 2f));
            var before = (float)blood.Comp.Solution.GetTotalPrototypeQuantity(Ethanol.Prototype);
            Breathe(humanUid);
            Assert.That((float)blood.Comp.Solution.GetTotalPrototypeQuantity(Ethanol.Prototype) - before, Is.EqualTo(waiting).Within(5).Percent, "What waited in the lungs stayed there.");
        });
    }

    private void Breathe(EntityUid humanUid)
    {
        var respiratorSystem = Pair.Server.System<RespiratorSystem>();
        respiratorSystem.Inhale(humanUid);
        respiratorSystem.Exhale(humanUid, new GasMixture());
    }

    private float LungVolume(EntityUid humanUid)
    {
        var entityManager = Pair.Server.EntMan;
        Assert.That(entityManager.System<BodySystem>().TryGetOrgansWithComponent<LungComponent>((humanUid, null), out var lungs));
        Assert.That(entityManager.System<SharedSolutionContainerSystem>().TryGetSolution(lungs[0].Owner, lungs[0].Comp.SolutionName, out _, out var solution));
        return (float)solution!.MaxVolume;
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
            var tankAir = ConnectTank(humanUid, room.Owner);
            var benzene = new KsFluidMixture();
            benzene.SetAmount(Benzene, new KsFluidAmount(0f, 0f, tankAir.TotalMoles * 0.5f));
            tankAir.KsTryAddFluid(benzene);

            server.System<RespiratorSystem>().Inhale(humanUid);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(BreathedIn(humanUid), Is.Zero, "Internals let the room's vapor through.");
                Assert.That(Moles(tankAir, Benzene) / tankAir.TotalMoles, Is.EqualTo(0.5f).Within(0.01).Percent, "The tank gave its vapor at another rate than its gas.");
            }
        });
    }
}
