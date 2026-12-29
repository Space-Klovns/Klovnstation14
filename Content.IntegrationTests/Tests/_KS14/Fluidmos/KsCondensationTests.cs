#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Fluidmos;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Reactions;
using Content.Server.Chemistry.TileReactions;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Atmos;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.TileEffects.Effects;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Prototypes;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using System.Linq;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Linked gases condense out of tile air into the tile's puddle past saturation, and not within the supersaturation
///         margin, and their reactions stop at each gas's critical temperature.
/// </summary>
[TestOf(typeof(KsCondensationReaction))]
public sealed class KsCondensationTests : GameTest
{
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";
    private static readonly ProtoId<ReagentPrototype> PlasmaReagent = "Plasma";

    private const float ColdTemperature = 283.15f;

    /// <summary>
    ///     A cold test map whose whole atmosphere holds <paramref name="saturation"/> times the water vapor that saturates
    ///         it, so the tile under test stays that humid rather than losing its vapor to its neighbours.
    /// </summary>
    private async Task<TestMapData> CreateHumidTestMap(float saturation)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<KsFluidmosPropertiesSystem>().TryGetProperties(WaterReagent, out var water));
            var saturationPressure = KsPhaseMath.SaturationPressure(water!.VaporizationEntropy, water.BoilingPoint, ColdTemperature);

            var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = ColdTemperature };
            mixture.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            mixture.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            mixture.SetMoles(Gas.WaterVapor, saturation * saturationPressure * mixture.Volume / (Atmospherics.R * ColdTemperature));

            server.EntMan.System<AtmosphereSystem>().SetMapAtmosphere(testMap.MapUid, space: false, mixture);
            server.EntMan.EnsureComponent<GridAtmosphereComponent>(testMap.Grid.Owner);
        });

        return testMap;
    }

    private int PuddlesWithWater(TestMapData testMap)
    {
        var server = Pair.Server;
        var count = 0;
        var query = server.EntMan.AllEntityQueryEnumerator<PuddleComponent, TransformComponent>();
        while (query.MoveNext(out _, out var puddleComponent, out var transformComponent))
        {
            if (transformComponent.GridUid == testMap.Grid.Owner &&
                puddleComponent.Solution is { } solution &&
                solution.Comp.Solution.GetTotalPrototypeQuantity(WaterReagent) > FixedPoint2.Zero)
                count++;
        }

        return count;
    }

    [Test]
    public async Task SupersaturatedSteamOnAColdTileLeavesOnePuddle()
    {
        var server = Pair.Server;
        var testMap = await CreateHumidTestMap(saturation: 5f);
        await server.WaitRunTicks(90);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<PuddleSystem>().TryGetCachedPuddle(testMap.Grid.Owner, testMap.Tile.GridIndices, out var puddle),
                "Supersaturated steam on a cold tile left no puddle.");
            Assert.That(PuddlesWithWater(testMap), Is.EqualTo(1), "Condensation made more than one puddle on the tile.");
        });
    }

    /// <summary>
    ///     A tile's steam condenses at the rate the law gives per second of the game, whatever part of an atmos cycle its
    ///         reactions run in. The rate is read off the tile as it goes, so its own latent heat and drying are in it.
    /// </summary>
    [Test]
    public async Task ATileCondensesAtTheStatedRate()
    {
        var server = Pair.Server;
        var testMap = await CreateHumidTestMap(saturation: 5f);
        var atmosphereSystem = server.System<AtmosphereSystem>();
        var tickSeconds = (float)server.Timing.TickPeriod.TotalSeconds;
        var expectedMoles = 0f;
        KsFluidReagentProperties water = null!;

        await server.WaitPost(() => server.System<KsFluidmosPropertiesSystem>().TryGetProperties(WaterReagent, out water!));

        // Many cycles, so that the one under way at either end hardly counts.
        var ticks = (int)MathF.Ceiling(25f * atmosphereSystem.RealAtmosTime() / tickSeconds);
        for (var i = 0; i < ticks; i++)
        {
            await server.WaitPost(() =>
            {
                // Kept awake, as a tile atmos lets sleep reacts to nothing.
                if (atmosphereSystem.GetTileMixture(testMap.Grid.Owner, testMap.MapUid, testMap.Tile.GridIndices, excite: true) is { Immutable: false } air)
                    expectedMoles += KsTileCondensation.GetCondensingMoles(water, air, air.GetMoles(Gas.WaterVapor), tickSeconds);
            });
            await server.WaitRunTicks(1);
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<PuddleSystem>().TryGetCachedPuddle(testMap.Grid.Owner, testMap.Tile.GridIndices, out var puddle), "Nothing condensed.");
            var solutionEntity = puddle.Comp.Solution!.Value;
            var condensedMoles = (float)solutionEntity.Comp.Solution.GetTotalPrototypeQuantity(WaterReagent) * water.MolesPerUnit;
            Assert.That(condensedMoles, Is.EqualTo(expectedMoles).Within(15).Percent, "Tile condensation does not run at its rate per second of game time.");
        });
    }

    /// <summary>
    ///     Within the margin, nothing condenses; just past it, something does. Checked on the rate itself, since a single
    ///         reaction just past saturation condenses less than the 0.01u a puddle can hold either way.
    /// </summary>
    [Test]
    public async Task NothingCondensesWithinTheSupersaturationMargin()
    {
        var server = Pair.Server;

        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<KsFluidmosPropertiesSystem>().TryGetProperties(WaterReagent, out var water));
            var saturationPressure = KsPhaseMath.SaturationPressure(water!.VaporizationEntropy, water.BoilingPoint, ColdTemperature);

            GasMixture Humid(float saturation)
            {
                var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = ColdTemperature };
                mixture.SetMoles(Gas.WaterVapor, saturation * saturationPressure * mixture.Volume / (Atmospherics.R * ColdTemperature));
                return mixture;
            }

            float Condensing(float saturation, float seconds)
            {
                var mixture = Humid(saturation);
                return KsTileCondensation.GetCondensingMoles(water, mixture, mixture.GetMoles(Gas.WaterVapor), seconds);
            }

            const float seconds = 1f;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Condensing(1f + KsFluidmos.SupersaturationMargin * 0.9f, seconds),
                    Is.Zero, "Vapor within the supersaturation margin condensed.");
                Assert.That(Condensing(1f + KsFluidmos.SupersaturationMargin * 2f, seconds),
                    Is.GreaterThan(0f), "Vapor past the supersaturation margin did not condense.");

                // So little time that the flux alone comes to less than the 0.01u a puddle can take.
                var humid = Humid(1f + KsFluidmos.SupersaturationMargin * 2f);
                var heatCapacity = server.System<AtmosphereSystem>().GetHeatCapacity(humid, applyScaling: true);
                var turn = new KsTileCondensation.Turn(humid, heatCapacity, seconds: 0.1f, minimumUnitsPerSecond: 0.1f);
                Assert.That(FixedPoint2.New(turn.GetUnits(water, humid.GetMoles(Gas.WaterVapor)).Units),
                    Is.EqualTo(FixedPoint2.Epsilon), "The last of the steam past saturation never condenses.");
            }
        });
    }

    /// <summary>
    ///     Plasma's partials give its puddles the boiling and freezing of a linked reagent, keeping upstream's data.
    /// </summary>
    [Test]
    public async Task PlasmaPuddlesBoilAndFreeze()
    {
        var server = Pair.Server;

        await server.WaitAssertion(() =>
        {
            var reagent = server.ProtoMan.Index(PlasmaReagent);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(reagent.KsTileEffects.OfType<BoilTileEffect>().Count(), Is.EqualTo(1), "Plasma puddles don't boil.");
                Assert.That(reagent.KsTileEffects.OfType<FreezeTileEffect>().Count(), Is.EqualTo(1), "Plasma puddles don't freeze.");
                Assert.That(reagent.TileReactions?.OfType<FlammableTileReaction>().Any(), Is.True, "Plasma lost upstream's data.");
            }
        });
    }

    [Test]
    public async Task ReactionsStopAtEachLinkedGassCriticalTemperature()
    {
        var server = Pair.Server;
        var propertiesSystem = server.System<KsFluidmosPropertiesSystem>();

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                for (var gasIndex = 0; gasIndex < propertiesSystem.ByGas.Length; gasIndex++)
                {
                    if (propertiesSystem.ByGas[gasIndex] == null)
                        continue;

                    var gas = (Gas)gasIndex;
                    var reactionId = new ProtoId<GasReactionPrototype>($"KsCondensation{gas}");
                    Assert.That(server.ProtoMan.TryIndex(reactionId, out var reaction), $"Linked gas {gas} has no condensation reaction.");

                    var gasPrototype = server.ProtoMan.Index<GasPrototype>(gas.ToString());
                    Assert.That(gasPrototype.KsVanDerWaalsA, Is.Not.Null, $"Linked gas {gas} has no van der Waals constants.");
                    var criticalTemperature = KsThrottling.CriticalTemperature(gasPrototype.KsVanDerWaalsA!.Value, gasPrototype.KsVanDerWaalsB!.Value);

                    Assert.That(reaction!.MaximumTemperatureRequirement, Is.EqualTo(criticalTemperature).Within(0.5f),
                        $"{reactionId}'s maximum temperature is not {gas}'s critical temperature.");
                }
            }
        });
    }
}
