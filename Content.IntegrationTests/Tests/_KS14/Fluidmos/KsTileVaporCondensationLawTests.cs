#nullable enable
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Fluidmos;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.FixedPoint;
using Robust.Shared.Random;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     How fast vapor past saturation condenses, how much of it, and with what heat.
/// </summary>
[TestOf(typeof(KsTileCondensation))]
public sealed class KsTileVaporCondensationLawTests : KsTileVaporCondensationTestBase
{
    /// <summary>
    ///     A little of it too, where a turn comes to about the least a puddle can take.
    /// </summary>
    [Test]
    public async Task VaporCondensesAtTheRateOfLinkedGasWhateverTheInterval([Values(0f, 6f)] float interval, [Values(100f, 4f)] float units)
    {
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporCondenseInterval, interval);
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            // Hundredths of a unit are rounded at random.
            Pair.Server.ResolveDependency<IRobustRandom>().SetSeed(1);
            AddUnits(room, Corner, Oil, units);
            var air = Air(room, Corner);
            var expectedMoles = 0f;
            var before = Moles(air, Oil);
            const int cycles = 400;
            for (var i = 0; i < cycles; i++)
            {
                expectedMoles += KsTileCondensation.GetCondensingMoles(Properties(Oil), air, Moles(air, Oil), Atmosphere.RealAtmosTime());
                CycleAndCondense(room, 1);
            }

            // At worst each cycle is off by half a hundredth, either way. That adds up as its root.
            var rounding = 3f * 0.005f * MathF.Sqrt(cycles) * Properties(Oil).MolesPerUnit;
            Assert.That(before - Moles(air, Oil), Is.EqualTo(expectedMoles).Within(expectedMoles * 0.05f + rounding), "Vapor doesn't condense at the stated rate.");
        });
    }

    [Test]
    public async Task CondensingWarmsTheAirByItsLatentHeatAndNoFurtherThanTheDewPoint()
    {
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            var properties = Properties(Oil);
            AddUnits(room, Corner, Oil, 100f);
            var air = Air(room, Corner);
            var temperature = air.Temperature;
            var units = Units(air, Oil);
            Assert.That(Condensation.Condense(air, seconds: 3f), Is.Not.Null);
            Assert.That(Atmosphere.GetHeatCapacity(air, applyScaling: true) * (air.Temperature - temperature),
                Is.EqualTo((units - Units(air, Oil)) * properties.LatentHeat).Within(1).Percent, "The air didn't warm by the latent heat.");
        });
    }

    /// <summary>
    ///     Air of only vapor has little to take up heat with, and a turn this long would condense a lot of it. Two reagents
    ///         warm the same air.
    /// </summary>
    [Test]
    public async Task CondensingWarmsTheAirNoFurtherThanTheDewPoint([Values] bool two)
    {
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            var properties = Properties(Oil);
            var air = Air(room, Corner);
            air.Clear();
            air.Temperature = 285f;
            AddUnits(room, Corner, Oil, 100f);
            var dewPoint = KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, air.Pressure);
            if (two)
                AddUnits(room, Corner, OtherOil, 100f);

            Assert.That(Condensation.Condense(air, seconds: 60f), Is.Not.Null);
            Assert.That(air.Temperature, Is.GreaterThan(285f).And.LessThanOrEqualTo(dewPoint + 0.1f), "Condensing heated the air past where it can condense.");
        });
    }

    [Test]
    public async Task WhatLeavesTheAirIsWhatThePuddleGets()
    {
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            var air = Air(room, Corner);
            AddUnits(room, Corner, Oil, 100f);
            for (var seconds = 1f; seconds < 30f; seconds += 0.5f)
            {
                var before = Units(air, Oil);
                var liquid = Condensation.Condense(air, seconds);
                Assert.That((float)(liquid?.Volume ?? FixedPoint2.Zero), Is.EqualTo(before - Units(air, Oil)).Within(0.001f), "Rounding made or lost some.");
            }
        });
    }

    /// <summary>
    ///     Two people's blood is one reagent to the air, though it is kept apart.
    /// </summary>
    [Test]
    public async Task ReagentsThatDifferOnlyInDataCondenseByAllThereIsOfThem()
    {
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            var air = Air(room, Corner);
            Atmosphere.GetGridTileMixture(room.Owner, Corner, excite: false)!.Temperature = 420f;
            var saturation = SaturationMoles(Oil, air.Temperature);
            Add(room, Corner, Oil, saturation * 0.8f);
            Assert.That(Condensation.Condense(air, seconds: 30f), Is.Null, "It is past saturation alone, so this shows nothing.");
            Add(room, Corner, BloodyOil, saturation * 0.8f);
            var liquid = Condensation.Condense(air, seconds: 30f);
            Assert.That(liquid, Is.Not.Null, "Each data was held to a saturation of its own.");
            Assert.That(liquid!.Contents, Has.Count.EqualTo(2), "Only one of the two condensed.");
        });
    }

    /// <summary>
    ///     A puddle that dries does so at a fixed rate, and what dries is gone. Drops that can't keep up with that would use the
    ///         vapor up one by one.
    /// </summary>
    [Test]
    public async Task ThinFumesOfWhatDriesFasterThanItCondensesStayInTheAir()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporTraceSeconds, 0f);
        var room = await CreateRoom(size: 1);
        var before = 0d;
        await server.WaitPost(() =>
        {
            // As much as condenses exactly as fast as it dries.
            var properties = Properties(DryingOil);
            var dryingMoles = (float)server.ProtoMan.Index(DryingOil.Prototype).EvaporationSpeed * properties.MolesPerUnit;
            var perUnit = KsTileCondensation.GetCondensingMoles(properties, Air(room, Corner), properties.MolesPerUnit, seconds: 1f);
            AddUnits(room, Corner, DryingOil, dryingMoles / perUnit);
            before = Total(room, DryingOil);
        });

        // A second at a time, as puddles dry.
        for (var i = 0; i < 40; i++)
        {
            await server.WaitPost(() => Cycle(room, (int)MathF.Ceiling(1f / Atmosphere.RealAtmosTime())));
            await Pair.RunTicksSync(server.Timing.TickRate);
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(Puddles(room), Is.Empty, "Drops come and dry up again.");
            Assert.That(Total(room, DryingOil), Is.EqualTo(before).Within(0.1).Percent, "Fumes are used up by drops that dry.");
            AddUnits(room, Corner, DryingOil, 1000f);
            Assert.That(Condensation.TryQueue(room.Owner, Corner, Air(room, Corner), 5), "Not even a thick cloud of it condenses, so this shows nothing.");
        });
    }
}
