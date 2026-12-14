#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Spawner;
using System.IO;
using System.Linq;
using Serilog.Events;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.RandomCollective;

/// <summary>
///     A grid carrying a <see cref="KsRandomCollectiveScopeComponent"/> with no spawners in it must initialise cleanly.
/// </summary>
public sealed class KsRandomCollectiveScopeTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task TestEmptyScopeMapInit()
    {
        EntityUid gridUid = default;
        await Server.WaitAssertion(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var mapUid = mapSystem.CreateMap(out var mapId, runMapInit: false);
            var grid = mapSystem.CreateGridEntity(mapId);
            gridUid = grid.Owner;
            SEntMan.AddComponent<KsRandomCollectiveScopeComponent>(gridUid);

            Assert.DoesNotThrow(() => mapSystem.InitializeMap(mapId));
            Assert.That(SEntMan.HasComponent<KsRandomCollectiveScopeComponent>(gridUid), Is.False);

            SEntMan.DeleteEntity(mapUid);
        });
    }

    [Test]
    public async Task TestEmptyScopeSavedGridLoadsAndInitialises()
    {
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var mapUid = mapSystem.CreateMap(out var mapId, runMapInit: false);
            var grid = mapSystem.CreateGridEntity(mapId);
            SEntMan.AddComponent<KsRandomCollectiveScopeComponent>(grid.Owner);

            var writer = new StringWriter();
            Assert.That(SEntMan.System<MapLoaderSystem>().TrySaveGrid(grid.Owner, writer), Is.True);
            SEntMan.DeleteEntity(mapUid);

            using var reader = new StringReader(writer.ToString());
            var options = DeserializationOptions.Default with { InitializeMaps = true };
            Assert.That(SEntMan.System<MapLoaderSystem>().TryLoadGrid(reader, "ks-collective-test", out var loadedMap, out var loadedGrid, options),
                Is.True);
            
            SEntMan.DeleteEntity(loadedMap!.Value.Owner);
        });
    }

    private const string SpawnerId = "KsRandomCollectiveTestSpawner";
    private const string SpawnedId = "KsRandomCollectiveTestSpawned";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {SpawnedId}

- type: entity
  id: {SpawnerId}
  components:
  - type: KsRandomCollectiveSpawner
    protoId: {SpawnedId}
";

    /// <summary>
    ///     A spawner appearing on an already initialised map creates its scope late, on an entity that is already map
    ///         initialised, so the scope's own map init runs inside that creation, before the spawner is registered.
    /// </summary>
    [Test]
    public async Task TestSpawnerOnInitialisedMapRegistersWithItsScope()
    {
        await Server.WaitAssertion(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var mapUid = mapSystem.CreateMap(out var mapId);
            var grid = mapSystem.CreateGridEntity(mapId);
            mapSystem.SetTile(grid, new Vector2i(0, 0), new Tile(1));

            EntityUid spawner = default;
            Assert.DoesNotThrow(() => spawner = SEntMan.SpawnEntity(SpawnerId, new EntityCoordinates(grid.Owner, 0.5f, 0.5f)));

            Assert.That(SEntMan.TryGetComponent<KsRandomCollectiveScopeComponent>(grid.Owner, out var scope), Is.True);
            Assert.That(scope!.Spawners[SpawnedId], Does.Contain(spawner));

            SEntMan.DeleteEntity(mapUid);
        });
    }

    /// <summary>
    ///     A spawner that moves off the grid is not taken out of the scope when it is deleted (its scope is worked out
    ///         from where it is), so the scope can name a deleted entity. Saving and loading such a map, then running
    ///         its map init, must neither throw nor pick the deleted spawner.
    /// </summary>
    [Test]
    public async Task TestScopeNamingDeletedSpawnerSurvivesSaveLoadAndMapInit()
    {
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var mapUid = mapSystem.CreateMap(out var mapId, runMapInit: false);
            var grid = mapSystem.CreateGridEntity(mapId);
            mapSystem.SetTile(grid, new Vector2i(0, 0), new Tile(1));

            var kept = SEntMan.SpawnEntity(SpawnerId, new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            var removed = SEntMan.SpawnEntity(SpawnerId, new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            Assert.That(SEntMan.GetComponent<KsRandomCollectiveScopeComponent>(grid.Owner).Spawners[SpawnedId], Does.Contain(removed));

            transformSystem.SetCoordinates(removed, new EntityCoordinates(mapUid, 5f, 5f));
            SEntMan.DeleteEntity(removed);

            // Saving a reference to the deleted spawner is an error the serializer reports; that is the old crash's first half.
            bool Judge(string sawmillName, LogEvent message) =>
                sawmillName == "entity_serializer" && message.RenderMessage().Contains("deleted entity");

            var writer = new StringWriter();
            Pair.ServerLogHandler.JudgeLog += Judge;
            try
            {
                Assert.That(SEntMan.System<MapLoaderSystem>().TrySaveGrid(grid.Owner, writer), Is.True);
            }
            finally
            {
                Pair.ServerLogHandler.JudgeLog -= Judge;
            }

            using var reader = new StringReader(writer.ToString());
            Assert.That(SEntMan.System<MapLoaderSystem>().TryLoadGrid(reader, "ks-collective-test", out var loadedMap, out var loadedGrid,
                DeserializationOptions.Default with { InitializeMaps = true }), Is.True);

            // The kept spawner of the original map is untouched by any of that and still registered with its scope.
            Assert.That(SEntMan.EntityExists(kept));
            SEntMan.DeleteEntity(loadedMap!.Value.Owner);
            SEntMan.DeleteEntity(mapUid);
        });
    }

    /// <summary>
    ///     The same dangling entry, without a save: the scope's map init skips it and still spawns from the live spawner.
    /// </summary>
    [Test]
    public async Task TestMapInitSkipsDeletedSpawnerAndUsesLiveOne()
    {
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var mapUid = mapSystem.CreateMap(out var mapId, runMapInit: false);
            var grid = mapSystem.CreateGridEntity(mapId);
            mapSystem.SetTile(grid, new Vector2i(0, 0), new Tile(1));

            var kept = SEntMan.SpawnEntity(SpawnerId, new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            var removed = SEntMan.SpawnEntity(SpawnerId, new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            transformSystem.SetCoordinates(removed, new EntityCoordinates(mapUid, 5f, 5f));
            SEntMan.DeleteEntity(removed);

            Assert.DoesNotThrow(() => mapSystem.InitializeMap(mapId));
            Assert.That(SEntMan.IsQueuedForDeletion(kept), "the live spawner was used up");
            Assert.That(SEntMan.AllEntities<MetaDataComponent>().Count(entity => SEntMan.GetComponent<MetaDataComponent>(entity).EntityPrototype?.ID == SpawnedId), Is.EqualTo(1));

            SEntMan.DeleteEntity(mapUid);
        });
    }
}
