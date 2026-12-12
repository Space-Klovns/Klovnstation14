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
///     Ammonia and oxygen only burn if their air is dense enough: at or above the pressure their reaction prototype asks
///         for, as that air would have it at room temperature. This holds whether the whole mixture reacts or a hotspot
///         reacts on a hot slice of a tile's air, and however hot a spark has made the air.
/// </summary>
[TestOf(typeof(AmmoniaOxygenReaction))]
public sealed class KsAmmoniaBurnPressureTest : GameTest
{
    // An instance field: gas reactions are server-only, and the linter checks static ids on the client too.
    private readonly ProtoId<GasReactionPrototype> _reactionPrototype = "AmmoniaOxygenReaction";

    private static readonly EntProtoId WallPrototype = "WallSolid";

    private const float Temperature = 400f;
    private const float Volume = Atmospherics.CellVolume;
    private const int TicksPerSecond = 30;

    private float GetMinimumPressure()
    {
        var reaction = Pair.Server.ProtoMan.Index(_reactionPrototype);
        var effects = (List<IGasReactionEffect>) typeof(GasReactionPrototype)
            .GetField("_effects", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reaction)!;
        var minimumPressure = effects.OfType<AmmoniaOxygenReaction>().Single().MinimumPressure;
        Assert.That(minimumPressure, Is.GreaterThan(0f), "The reaction has no minimum pressure.");
        return minimumPressure;
    }

    /// <summary>
    ///     Fills with half ammonia, half oxygen, as much as makes <paramref name="roomTemperaturePressure"/> at
    ///         <see cref="Atmospherics.T20C"/>, then sets the temperature.
    /// </summary>
    private static void Fill(GasMixture mixture, float roomTemperaturePressure, float temperature)
    {
        mixture.Clear();
        mixture.Temperature = temperature;
        var moles = roomTemperaturePressure * mixture.Volume / (Atmospherics.R * Atmospherics.T20C);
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

            // Heat raises the pressure well past the minimum, but adds no gas.
            Fill(mixture, minimumPressure * 0.9f, Temperature * 10f);
            Assert.That(mixture.Pressure, Is.GreaterThan(minimumPressure), "The heat did not raise the pressure, so this proves nothing.");
            ammoniaBefore = mixture.GetMoles(Gas.Ammonia);
            atmosphereSystem.React(mixture, null);
            Assert.That(mixture.GetMoles(Gas.Ammonia), Is.EqualTo(ammoniaBefore), "Air too thin to burn burned once it was heated.");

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

    /// <summary>
    ///     A spark in a room at normal pressure merges its hot slice back into the room's air, which heats it past the
    ///         minimum pressure; that air is still too thin to burn. The same spark lights a room filled past the minimum.
    /// </summary>
    [Test]
    public async Task TestSparkDoesNotBurnRoomAtNormalPressure()
    {
        var server = Pair.Server;
        var entityManager = server.EntMan;
        var atmosphereSystem = entityManager.System<AtmosphereSystem>();
        var mapSystem = entityManager.System<SharedMapSystem>();
        var minimumPressure = GetMinimumPressure();
        Assert.That(minimumPressure, Is.GreaterThan(Atmospherics.OneAtmosphere), "A room at normal pressure burns anyway, so this proves nothing.");

        var testMap = await Pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;
        var roomTile = new Vector2i(0, 0);
        var compressedTile = new Vector2i(2, 0);

        // Two one-tile rooms, walled in apart.
        await server.WaitPost(() =>
        {
            for (var x = -1; x <= compressedTile.X + 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    var tile = new Vector2i(x, y);
                    mapSystem.SetTile(gridUid, testMap.Grid.Comp, tile, testMap.Tile.Tile);
                    if (tile != roomTile && tile != compressedTile)
                        entityManager.SpawnEntity(WallPrototype, mapSystem.GridTileToLocal(gridUid, testMap.Grid.Comp, tile));
                }
            }

            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);
        });
        await server.WaitRunTicks(TicksPerSecond);

        GasMixture GetAir(Vector2i tile)
        {
            var mixture = atmosphereSystem.GetTileMixture((gridUid, null, null), null, tile, excite: true);
            Assert.That(mixture, Is.Not.Null, $"Tile {tile} has no air.");
            return mixture!;
        }

        await server.WaitPost(() =>
        {
            Fill(GetAir(roomTile), Atmospherics.OneAtmosphere, Atmospherics.T20C);
            Fill(GetAir(compressedTile), minimumPressure * 1.1f, Atmospherics.T20C);
            atmosphereSystem.HotspotExpose(gridUid, roomTile, 5000f, 50f);
            atmosphereSystem.HotspotExpose(gridUid, compressedTile, 5000f, 50f);
        });
        await server.WaitRunTicks(TicksPerSecond * 10);

        await server.WaitAssertion(() =>
        {
            var room = GetAir(roomTile);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(room.Temperature, Is.GreaterThan(Atmospherics.T20C + 10f), "The spark did not heat the room, so this proves nothing.");
                Assert.That(GetAir(compressedTile).GetMoles(Gas.NitrousOxide), Is.GreaterThan(0f), "The spark did not light the compressed room, so this proves nothing.");
                Assert.That(room.GetMoles(Gas.NitrousOxide), Is.EqualTo(0f), "A spark burned a room at normal pressure.");
            }
        });
    }
}
