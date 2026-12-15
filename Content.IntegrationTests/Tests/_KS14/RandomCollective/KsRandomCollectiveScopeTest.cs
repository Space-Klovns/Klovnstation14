#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Spawner;
using System.IO;
using System.Linq;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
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
            Assert.That(SEntMan.System<MapLoaderSystem>().TryLoadGrid(reader, "ks-collective-test", out var loadedMap, out _, options),
                Is.True);

            SEntMan.DeleteEntity(loadedMap!.Value.Owner);
        });
    }

    private const string SpawnerPrototype = "KsRandomCollectiveTestSpawner";
    private const string SpawnedPrototype = "KsRandomCollectiveTestSpawned";

    private readonly EntProtoId _spawnerId = SpawnerPrototype;
    private readonly EntProtoId _spawnedId = SpawnedPrototype;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {SpawnedPrototype}

- type: entity
  id: {SpawnerPrototype}
  components:
  - type: KsRandomCollectiveSpawner
    protoId: {SpawnedPrototype}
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
            Assert.DoesNotThrow(() => spawner = SEntMan.SpawnEntity(_spawnerId, new EntityCoordinates(grid.Owner, 0.5f, 0.5f)));

            Assert.That(SEntMan.TryGetComponent<KsRandomCollectiveScopeComponent>(grid.Owner, out var scope), Is.True);
            Assert.That(scope!.Spawners[_spawnedId], Does.Contain(spawner));

            SEntMan.DeleteEntity(mapUid);
        });
    }

    /// <summary>
    ///     A spawner that moved off its scope's grid and was deleted is no longer listed in the scope. Saving and
    ///         loading such a map, then running its map init, neither throws nor picks the deleted spawner.
    /// </summary>
    [Test]
    public async Task TestMovedAndDeletedSpawnerLeavesItsScopeAndSurvivesSaveLoadAndMapInit()
    {
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var mapUid = mapSystem.CreateMap(out var mapId, runMapInit: false);
            var grid = mapSystem.CreateGridEntity(mapId);
            mapSystem.SetTile(grid, new Vector2i(0, 0), new Tile(1));

            var kept = SEntMan.SpawnEntity(_spawnerId, new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            var removed = SEntMan.SpawnEntity(_spawnerId, new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            var scope = SEntMan.GetComponent<KsRandomCollectiveScopeComponent>(grid.Owner);
            Assert.That(scope.Spawners[_spawnedId], Does.Contain(removed));

            transformSystem.SetCoordinates(removed, new EntityCoordinates(mapUid, 5f, 5f));
            SEntMan.DeleteEntity(removed);

            Assert.That(scope.Spawners[_spawnedId], Does.Not.Contain(removed), "the deleted spawner is still listed in its scope");
            Assert.That(scope.Spawners[_spawnedId], Does.Contain(kept));

            var writer = new StringWriter();
            Assert.That(SEntMan.System<MapLoaderSystem>().TrySaveGrid(grid.Owner, writer), Is.True);

            using var reader = new StringReader(writer.ToString());
            Assert.That(SEntMan.System<MapLoaderSystem>().TryLoadGrid(reader, "ks-collective-test", out var loadedMap, out _,
                DeserializationOptions.Default with { InitializeMaps = true }), Is.True);

            // The kept spawner of the original map is untouched by any of that and still registered with its scope.
            Assert.That(SEntMan.EntityExists(kept));
            SEntMan.DeleteEntity(loadedMap!.Value.Owner);
            SEntMan.DeleteEntity(mapUid);
        });
    }

    /// <summary>
    ///     The same moved and deleted spawner, without a save: the scope's map init spawns from the live spawner only.
    /// </summary>
    [Test]
    public async Task TestMapInitUsesTheLiveSpawnerAfterAnotherWasMovedAndDeleted()
    {
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var mapUid = mapSystem.CreateMap(out var mapId, runMapInit: false);
            var grid = mapSystem.CreateGridEntity(mapId);
            mapSystem.SetTile(grid, new Vector2i(0, 0), new Tile(1));

            var kept = SEntMan.SpawnEntity(_spawnerId, new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            var removed = SEntMan.SpawnEntity(_spawnerId, new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            transformSystem.SetCoordinates(removed, new EntityCoordinates(mapUid, 5f, 5f));
            SEntMan.DeleteEntity(removed);

            Assert.DoesNotThrow(() => mapSystem.InitializeMap(mapId));
            Assert.That(SEntMan.IsQueuedForDeletion(kept), "the live spawner was used up");
            Assert.That(SEntMan.AllEntities<MetaDataComponent>().Count(entity => SEntMan.GetComponent<MetaDataComponent>(entity).EntityPrototype?.ID == SpawnedPrototype), Is.EqualTo(1));

            SEntMan.DeleteEntity(mapUid);
        });
    }
}
