#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Atmos.ChemicalFire;
using Content.Shared._KS14.TileEffects.Effects;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ChemicalFire;

/// <summary>
///     Spilled ammonia burns as a chemical fire once hot enough, and keeps the fluidmos boil effect it already had.
///         Covers the <c>!PartialOnly</c> in <c>Reagents/Partials/chemical_fire.yml</c>: a partial that stopped applying
///         looks exactly like the unmodified reagent.
/// </summary>
[TestFixture]
[TestOf(typeof(ChemicalFireTileEffect))]
public sealed class KsAmmoniaChemicalFireTest : GameTest
{
    private static readonly ProtoId<ReagentPrototype> AmmoniaReagent = "Ammonia";

    private const int TicksPerSecond = 30;

    private float IgnitionTemperature()
    {
        var fire = SProtoMan.Index(AmmoniaReagent).KsTileEffects
            .OfType<LogicAndTileEffect>()
            .FirstOrDefault(effect => effect.Effects.OfType<ChemicalFireTileEffect>().Any());
        Assert.That(fire, Is.Not.Null, "Ammonia has no chemical fire tile effect: the partial did not apply.");

        return fire!.Conditions.OfType<CheckTemperatureTileEffect>().Single().Minimum!.Value;
    }

    private async Task<bool> SpillAndCheckBurning(float temperature)
    {
        var server = Pair.Server;
        var entityManager = server.EntMan;
        var testMap = await Pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;
        var tile = testMap.Tile.GridIndices;

        await server.WaitPost(() =>
        {
            // Breathable air, so the tile is not space and the fire has something to burn in.
            var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            mixture.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            mixture.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            entityManager.System<AtmosphereSystem>().SetMapAtmosphere(testMap.MapUid, space: false, mixture);
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            var tileRef = entityManager.System<SharedMapSystem>().GetTileRef(gridUid, testMap.Grid.Comp, tile);
            var spilled = new Solution(AmmoniaReagent.Id, FixedPoint2.New(30f)) { Temperature = temperature };
            Assert.That(entityManager.System<PuddleSystem>().TrySpillAt(tileRef, spilled, out _, sound: false, tileReact: false),
                "Puddle failed to spill.");
        });

        // Watched every tick: a hot puddle boils away, and the fire it lit goes out soon after.
        var burning = false;
        for (var tick = 0; tick < TicksPerSecond * 3 && !burning; tick++)
        {
            await server.WaitRunTicks(1);
            await server.WaitPost(() =>
            {
                burning = entityManager.System<SharedChemicalFireSystem>().GetTileChemicalFires((gridUid, null), tile) is { Fires.Count: > 0 };
            });
        }

        return burning;
    }

    [Test]
    public async Task AmmoniaPuddleBurnsOnlyAboveItsIgnitionPoint()
    {
        var ignition = IgnitionTemperature();

        Assert.That(await SpillAndCheckBurning(ignition - 40f), Is.False,
            "A puddle below the ignition point must not burn.");
        Assert.That(await SpillAndCheckBurning(ignition + 40f), Is.True,
            "A puddle above the ignition point must burn as a chemical fire.");
    }

    [Test]
    public void AmmoniaStillBoilsAndKeepsTheFire()
    {
        var effects = SProtoMan.Index(AmmoniaReagent).KsTileEffects;

        Assert.That(effects.OfType<BoilTileEffect>(), Is.Not.Empty, "The fluidmos boil effect was lost in the merge.");
        Assert.That(effects.OfType<LogicAndTileEffect>(), Is.Not.Empty, "The chemical fire effect was lost in the merge.");
    }
}
