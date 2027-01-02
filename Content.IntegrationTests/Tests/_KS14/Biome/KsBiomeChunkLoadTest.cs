#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Parallax;
using Content.Shared.Parallax.Biomes;
using Content.Shared.Parallax.Biomes.Markers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Biome;

[TestFixture]
[TestOf(typeof(BiomeSystem))]
public sealed class KsBiomeChunkLoadTest : GameTest
{
    private const float TinyBudgetMs = 0.001f;
    private const int DrainUpdateCap = 2000;

    private const string MarkerLayerId = "KsTestBiomeChunkMarkers";
    private readonly ProtoId<BiomeMarkerLayerPrototype> _markerLayer = MarkerLayerId;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: biomeMarkerLayer
  id: {MarkerLayerId}
  size: 128
  prototype: Pickaxe
";

    private static readonly ProtoId<BiomeTemplatePrototype> BiomeTemplate = "Snow";

    private async Task<(EntityUid Planet, EntityUid Player, MapId MapId)> Setup()
    {
        var map = await Pair.CreateTestMap();
        EntityUid planet = default;
        EntityUid player = default;
        await Server.WaitPost(() =>
        {
            Server.EntMan.DeleteEntity(map.Grid);
            planet = map.MapUid;
            Server.System<BiomeSystem>().EnsurePlanet(planet, Server.ProtoMan.Index(BiomeTemplate), seed: 7);
            player = Server.EntMan.SpawnEntity(null, new MapCoordinates(0f, 0f, map.MapId));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, player);
        });
        return (planet, player, map.MapId);
    }

    /// <summary>
    ///     However far the player jumps, and whatever the per-tick budget, the chunk they stand in is generated
    ///         in the same update, so there is never an ungenerated tile under their feet.
    /// </summary>
    [Test]
    public async Task ChunkUnderPlayerLoadsSameUpdate()
    {
        var (planet, player, _) = await Setup();
        var transform = Server.System<SharedTransformSystem>();
        var biomeSystem = Server.System<BiomeSystem>();
        var mapSystem = Server.System<SharedMapSystem>();

        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(Content.Shared._KS14.CCVar.KsCCVars.BiomeChunkLoadBudgetMs, 0.001f);

            for (var step = 0; step < 25; step++)
            {
                var position = new Vector2(step * 83f - 400f, step * -47f + 200f);
                transform.SetWorldPosition(player, position);
                biomeSystem.Update(0.016f);

                var tile = new Vector2i((int)MathF.Floor(position.X), (int)MathF.Floor(position.Y));
                var grid = Server.EntMan.GetComponent<MapGridComponent>(planet);
                Assert.That(mapSystem.TryGetTileRef(planet, grid, tile, out var tileRef) && !tileRef.Tile.IsEmpty,
                    Is.True, $"no ground under the player at {tile} in the update they arrived");
            }
        });
    }

    /// <summary>
    ///     Runs updates at the player's place until the loaded set stops growing, up to a cap, and returns how many
    ///         updates that took.
    /// </summary>
    private int Drain(EntityUid planet, BiomeSystem biomeSystem)
    {
        var biome = Server.EntMan.GetComponent<BiomeComponent>(planet);
        var before = new HashSet<Vector2i>();
        for (var updates = 1; updates <= DrainUpdateCap; updates++)
        {
            biomeSystem.KsCopyLoadedChunks(biome, before);
            biomeSystem.Update(0.016f);
            if (biomeSystem.KsLoadedChunksMatch(biome, before))
                return updates;
        }

        Assert.Fail($"the chunk queue did not drain in {DrainUpdateCap} updates");
        return DrainUpdateCap;
    }

    /// <summary>
    ///     A tiny budget defers chunks that no one stands in, and the deferred ones all load in later updates.
    /// </summary>
    [Test]
    public async Task DeferredChunksLoadOnLaterUpdates()
    {
        var (planet, player, _) = await Setup();
        var transform = Server.System<SharedTransformSystem>();
        var biomeSystem = Server.System<BiomeSystem>();
        var mapSystem = Server.System<SharedMapSystem>();

        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(Content.Shared._KS14.CCVar.KsCCVars.BiomeChunkLoadBudgetMs, TinyBudgetMs);
            var biome = Server.EntMan.GetComponent<BiomeComponent>(planet);

            transform.SetWorldPosition(player, new Vector2(500f, -300f));
            biomeSystem.Update(0.016f);
            var afterFirst = biome.LoadedChunks.Count;

            Drain(planet, biomeSystem);
            Assert.That(biome.LoadedChunks.Count, Is.GreaterThan(afterFirst),
                "nothing was deferred, so the budget did nothing");

            // Once the queue is drained every chunk in the area is loaded, so more updates change nothing.
            var settled = biome.LoadedChunks.Count;
            biomeSystem.Update(0.016f);
            Assert.That(biome.LoadedChunks.Count, Is.EqualTo(settled));
            Assert.That(mapSystem.TryGetTileRef(planet, Server.EntMan.GetComponent<MapGridComponent>(planet), new Vector2i(500, -300), out var tileRef) && !tileRef.Tile.IsEmpty, Is.True);
        });
    }

    /// <summary>
    ///     Chunks left behind unload a few at a time under the budget, and all of them go in the end.
    /// </summary>
    [Test]
    public async Task UnloadingIsSpreadOverUpdates()
    {
        var (planet, player, _) = await Setup();
        var transform = Server.System<SharedTransformSystem>();
        var biomeSystem = Server.System<BiomeSystem>();

        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(Content.Shared._KS14.CCVar.KsCCVars.BiomeChunkLoadBudgetMs, TinyBudgetMs);
            var biome = Server.EntMan.GetComponent<BiomeComponent>(planet);

            transform.SetWorldPosition(player, Vector2.Zero);
            Drain(planet, biomeSystem);
            var left = new HashSet<Vector2i>(biome.LoadedChunks);
            Assert.That(left.Count, Is.GreaterThan(2), "precondition: several chunks around the first place");

            transform.SetWorldPosition(player, new Vector2(5000f, 5000f));
            biomeSystem.Update(0.016f);
            Assert.That(left.Count(biome.LoadedChunks.Contains), Is.GreaterThan(0),
                "every chunk left behind unloaded in one update, so the unload budget did nothing");

            Drain(planet, biomeSystem);
            Assert.That(left.Count(biome.LoadedChunks.Contains), Is.EqualTo(0), "chunks left behind never unloaded");
        });
    }

    /// <summary>
    ///     Marker chunks are large: only the nearest one that is not built yet is asked for each update, so a place with
    ///         several of them in range gets them one after another.
    /// </summary>
    [Test]
    public async Task MarkerChunksBuildOneAtATime()
    {
        var (planet, player, _) = await Setup();
        var transform = Server.System<SharedTransformSystem>();
        var biomeSystem = Server.System<BiomeSystem>();

        await Server.WaitAssertion(() =>
        {
            var biome = Server.EntMan.GetComponent<BiomeComponent>(planet);
            biomeSystem.AddMarkerLayer(planet, biome, MarkerLayerId);

            int Built() => biomeSystem.KsCountLoadedMarkers(biome, _markerLayer);

            Server.CfgMan.SetCVar(Content.Shared._KS14.CCVar.KsCCVars.BiomeChunkLoadBudgetMs, TinyBudgetMs);
            transform.SetWorldPosition(player, Vector2.Zero);
            biomeSystem.Update(0.016f);
            Assert.That(Built(), Is.EqualTo(1), "a budgeted update builds one marker chunk");

            // Standing at a chunk corner puts four of them in range, so the rest follow on later updates.
            for (var update = 0; update < 10 && Built() < 4; update++)
            {
                biomeSystem.Update(0.016f);
            }

            Assert.That(Built(), Is.EqualTo(4), "the other marker chunks never got built");
        });
    }
}
