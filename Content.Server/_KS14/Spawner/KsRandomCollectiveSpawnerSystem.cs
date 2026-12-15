using System.Linq;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Spawner;

public sealed partial class KsRandomCollectiveSpawnerSystem : EntitySystem
{
    [Dependency] private IRobustRandom _robustRandom = default!;

    private EntityUid? GetScope(Entity<KsRandomCollectiveSpawnerComponent, TransformComponent> entity)
    {
        var scopeUid = entity.Comp1.Scope switch
        {
            KsRandomCollectiveSpawnScope.Grid => entity.Comp2.GridUid,
            KsRandomCollectiveSpawnScope.Map => entity.Comp2.MapUid,
            _ => throw new InvalidOperationException($"Invalid scope for {nameof(KsRandomCollectiveSpawnerComponent)}: {entity.Comp1.Scope}")
        };

        return scopeUid;
    }

    [SubscribeLocalEvent]
    private void OnSpawnerStartup(Entity<KsRandomCollectiveSpawnerComponent> entity, ref ComponentStartup args)
    {
        if (GetScope((entity, entity, Transform(entity))) is not { } scopeUid)
            return;

        // linq final boss without being linq
        EnsureComp<KsRandomCollectiveScopeComponent>(scopeUid).Spawners.GetOrNew(entity.Comp.ProtoId).Add(entity);
        entity.Comp.RegisteredScope = scopeUid;
    }

    [SubscribeLocalEvent]
    private void OnSpawnerShutdown(Entity<KsRandomCollectiveSpawnerComponent> entity, ref ComponentShutdown args)
    {
        // The scope it registered with, not the one it is in now: it may have moved since.
        if (entity.Comp.RegisteredScope is not { } scopeUid ||
            TerminatingOrDeleted(scopeUid) ||
            !TryComp<KsRandomCollectiveScopeComponent>(scopeUid, out var scopeComponent) ||
            !scopeComponent.Spawners.TryGetValue(entity.Comp.ProtoId, out var cache))
            return;

        cache.Remove(entity);
    }

    [SubscribeLocalEvent]
    private void OnScopeMapInit(Entity<KsRandomCollectiveScopeComponent> entity, ref MapInitEvent args)
    {
        if (entity.Comp.Spawners.Count == 0)
        {
            RemComp(entity, entity.Comp);
            return;
        }

        foreach (var (spawnedEntProtoId, spawnerUids) in entity.Comp.Spawners)
        {
            DebugTools.Assert(spawnerUids.All(spawnerUid => Exists(spawnerUid) && !TerminatingOrDeleted(spawnerUid)),
                $"{ToPrettyString(entity)} lists a spawner that no longer exists");

            if (spawnerUids.Count == 0)
                continue;

            var spawnCoordinates = Transform(_robustRandom.Pick(spawnerUids)).Coordinates;
            foreach (var otherSpawnerUid in spawnerUids)
                QueueDel(otherSpawnerUid);

            Spawn(spawnedEntProtoId, spawnCoordinates);
        }

        RemComp(entity, entity.Comp);
    }
}
