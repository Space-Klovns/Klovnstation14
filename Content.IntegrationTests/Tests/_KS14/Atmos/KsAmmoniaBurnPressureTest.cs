using System.Collections.Generic;
using Content.Server.Atmos;
using System.Linq;
using System.Reflection;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Reactions;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Reactions;
using Content.Shared.Atmos;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     Ammonia and oxygen only burn at or above the pressure their reaction prototype asks for, whether the whole
///         mixture reacts or a hotspot reacts on a hot slice of a tile's air.
/// </summary>
[TestOf(typeof(AmmoniaOxygenReaction))]
public sealed class KsAmmoniaBurnPressureTest : GameTest
{
    // An instance field: gas reactions are server-only, and the linter checks static ids on the client too.
    private readonly ProtoId<GasReactionPrototype> _reactionPrototype = "AmmoniaOxygenReaction";

    private const float Temperature = 400f;
    private const float Volume = Atmospherics.CellVolume;

    private float GetMinimumPressure()
    {
        var reaction = Pair.Server.ProtoMan.Index(_reactionPrototype);
        var effects = (List<IGasReactionEffect>) typeof(GasReactionPrototype)
            .GetField("_effects", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reaction)!;
        var minimumPressure = effects.OfType<AmmoniaOxygenReaction>().Single().MinimumPressure;
        Assert.That(minimumPressure, Is.GreaterThan(0f), "The reaction has no minimum pressure.");
        return minimumPressure;
    }

    private static void Fill(GasMixture mixture, float pressure, float temperature)
    {
        mixture.Clear();
        mixture.Temperature = temperature;
        var moles = pressure * mixture.Volume / (Atmospherics.R * temperature);
        mixture.SetMoles(Gas.Ammonia, moles / 2f);
        mixture.SetMoles(Gas.Oxygen, moles / 2f);
    }

    [Test]
    public async Task TestMixtureBurnsOnlyAtMinimumPressure()
    {
        var server = Pair.Server;
        var atmosphereSystem = server.EntMan.System<AtmosphereSystem>();
        var minimumPressure = GetMinimumPressure();

        await server.WaitAssertion(() =>
        {
            var mixture = new GasMixture(Volume);

            Fill(mixture, minimumPressure * 0.9f, Temperature);
            var ammoniaBefore = mixture.GetMoles(Gas.Ammonia);
            var result = atmosphereSystem.React(mixture, null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(result.HasFlag(ReactionResult.Reacting), Is.False, "It burned below the minimum pressure.");
                Assert.That(mixture.GetMoles(Gas.Ammonia), Is.EqualTo(ammoniaBefore));
            }

            Fill(mixture, minimumPressure * 1.1f, Temperature);
            ammoniaBefore = mixture.GetMoles(Gas.Ammonia);
            atmosphereSystem.React(mixture, null);
            Assert.That(mixture.GetMoles(Gas.Ammonia), Is.LessThan(ammoniaBefore), "It did not burn above the minimum pressure.");
        });
    }

    /// <summary>
    ///     A hotspot's slice of air is heated to the flame, which would read as a high pressure; what counts is the
    ///         tile's own. Reacted directly: once a hot slice is merged back it heats the tile, whose pressure then
    ///         rises on its own.
    /// </summary>
    [Test]
    public async Task TestHotspotSliceBurnsOnlyAtMinimumPressure()
    {
        var server = Pair.Server;
        var atmosphereSystem = server.EntMan.System<AtmosphereSystem>();
        var minimumPressure = GetMinimumPressure();
        var testMap = await Pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;
        var tilePosition = new Vector2i(0, 0);

        await server.WaitPost(() => server.EntMan.EnsureComponent<GridAtmosphereComponent>(gridUid));
        await server.WaitRunTicks(30);

        (float Before, float After) BurnSlice(float tilePressure)
        {
            var tile = server.EntMan.GetComponent<GridAtmosphereComponent>(gridUid).Tiles[tilePosition];
            Assert.That(tile.Air, Is.Not.Null);
            Assert.That(tile.Air!.Volume, Is.GreaterThan(0f), "The tile has no air to fill.");
            Fill(tile.Air, tilePressure, Temperature);

            var slice = tile.Air.RemoveVolume(Atmospherics.CellVolume / 2f);
            slice.Temperature = 5000f;
            var before = slice.GetMoles(Gas.Ammonia);
            atmosphereSystem.React(slice, tile);
            return (before, slice.GetMoles(Gas.Ammonia));
        }

        await server.WaitAssertion(() =>
        {
            var below = BurnSlice(minimumPressure * 0.9f);
            Assert.That(below.After, Is.EqualTo(below.Before), "A hotspot burned the air below the minimum pressure.");

            var above = BurnSlice(minimumPressure * 1.1f);
            Assert.That(above.After, Is.LessThan(above.Before), "A hotspot did not burn the air above the minimum pressure.");
        });
    }
}
