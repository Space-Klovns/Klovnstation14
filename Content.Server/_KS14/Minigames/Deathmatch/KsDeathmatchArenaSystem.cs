using Robust.Shared.Map;
using Content.Server.GameTicking;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared.Ghost;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Random;

namespace Content.Server._KS14.Minigames.Deathmatch;

/// <summary>An arena's life: loading its map, finding where players start, and removing it, ghosts and all.</summary>
public sealed partial class KsDeathmatchArenaSystem : EntitySystem
{
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private IRobustRandom _random = default!;

    /// <summary>Loads the arena of <paramref name="arena"/> for a lobby; null if the map would not load.</summary>
    public EntityUid? Load(KsDeathmatchMapPrototype arena, EntityUid lobby)
    {
        var options = DeserializationOptions.Default with { InitializeMaps = true };
        if (!_mapLoader.TryLoadMap(arena.MapPath, out var map, out _, options))
        {
            Log.Error($"Could not load the deathmatch map {arena.ID} from {arena.MapPath}");
            return null;
        }

        EnsureComp<KsDeathmatchArenaComponent>(map.Value).Lobby = lobby;
        EnsureComp<KsDeathmatchArenaMapComponent>(map.Value);
        return map.Value.Owner;
    }

    /// <summary>Where players can start in the arena, in random order.</summary>
    public List<EntityCoordinates> GetSpawns(EntityUid arenaMap)
    {
        var spawns = new List<EntityCoordinates>();
        var query = EntityQueryEnumerator<KsDeathmatchSpawnPointComponent, TransformComponent>();
        while (query.MoveNext(out _, out var transform))
        {
            if (transform.MapUid == arenaMap)
                spawns.Add(transform.Coordinates);
        }

        _random.Shuffle(spawns);
        return spawns;
    }

    /// <summary>Takes any ghost still watching to the observer spawn, then deletes the arena map.</summary>
    public void Delete(EntityUid arenaMap)
    {
        if (TerminatingOrDeleted(arenaMap))
            return;

        var observerSpawn = _gameTicker.GetObserverSpawnPoint();
        var ghosts = new List<EntityUid>();
        var query = EntityQueryEnumerator<GhostComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transform))
        {
            if (transform.MapUid == arenaMap)
                ghosts.Add(uid);
        }

        foreach (var ghost in ghosts)
        {
            _transformSystem.SetCoordinates(ghost, observerSpawn);
        }

        QueueDel(arenaMap);
    }
}
