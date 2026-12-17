using System.Numerics;
using Content.Client._KS14.PredictedSpawning;
using Content.Shared._KS14.Gathering;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Gathering;

/// <summary>
///     Predicts the visible result of a kept projectile gathering a rock: the rock is deleted with a predicted detach
///         (and re-detached if a server state restores it) until its server deletion arrives, and its loot is spawned as
///         a placeholder until the server's loot copy arrives and takes over.
/// </summary>
public sealed partial class KsPredictedGatheredSystem : KsSharedGatheringPredictionSystem
{
    /// <summary>
    ///     How long the marker and loot placeholders wait for the server's confirmation.
    /// </summary>
    public static readonly TimeSpan PredictionLifetime = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     How close a newly arrived server entity must be to a loot placeholder of the same prototype to take it over.
    /// </summary>
    private const float HandoverDistance = 1f;

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsTilePlaceholderSystem _tilePlaceholderSystem = default!;

    [Dependency] private EntityQuery<KsPredictedGatheredComponent> _gatheredQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        // Before physics, so a restored rock is detached again before it can collide or be drawn this tick.
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));
        EntityManager.EntityInitialized += OnEntityInitialized;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        EntityManager.EntityInitialized -= OnEntityInitialized;
    }

    public override void DeleteKeptGathered(EntityUid gathered)
    {
        if (TerminatingOrDeleted(gathered))
            return;

        if (!_gatheredQuery.TryComp(gathered, out var marker))
            marker = AddComp<KsPredictedGatheredComponent>(gathered);

        marker.ExpiryTime = _gameTiming.CurTime + PredictionLifetime;
    }

    public override void SpawnKeptLoot(EntProtoId prototype, EntityCoordinates coordinates)
    {
        _tilePlaceholderSystem.Spawn(prototype, coordinates, PredictionLifetime);
    }

    /// <summary>
    ///     Keeps anything from hitting the rock in the tick before its queued deletion detaches it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPreventCollide(Entity<KsPredictedGatheredComponent> entity, ref PreventCollideEvent args)
    {
        args.Cancelled = true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _gameTiming.CurTime;
        var enumerator = EntityQueryEnumerator<KsPredictedGatheredComponent>();
        while (enumerator.MoveNext(out var uid, out var marker))
        {
            if (curTime >= marker.ExpiryTime)
            {
                // Stop deleting it; the server's next state restores it if the gather was refused.
                RemCompDeferred<KsPredictedGatheredComponent>(uid);
                continue;
            }

            if ((MetaData(uid).Flags & MetaDataFlags.Detached) != 0 || EntityManager.IsQueuedForDeletion(uid))
                continue;

            // Queueing deletion of a networked entity is a predicted detach; a later server state may put it back,
            //      so do it again until the server's own deletion arrives. Outside the collision handler, never in it.
            QueueDel(uid);
        }
    }

    /// <summary>
    ///     The server's loot copy has arrived: it takes over from this client's placeholder of the same prototype and
    ///         position.
    /// </summary>
    private void OnEntityInitialized(Entity<MetaDataComponent> entity)
    {
        if (IsClientSide(entity.Owner) || TerminatingOrDeleted(entity.Owner))
            return;

        var prototypeId = entity.Comp.EntityPrototype?.ID;
        if (string.IsNullOrEmpty(prototypeId))
            return;

        var entityCoordinates = _transformSystem.GetMapCoordinates(entity.Owner);
        EntityUid? nearestPlaceholder = null;
        var nearestDistance = HandoverDistance;

        var enumerator = EntityQueryEnumerator<KsTilePlaceholderComponent, TransformComponent>();
        while (enumerator.MoveNext(out var placeholderUid, out _, out var placeholderTransform))
        {
            if (!_tilePlaceholderSystem.IsWaiting(placeholderUid) ||
                MetaData(placeholderUid).EntityPrototype?.ID != prototypeId)
            {
                continue;
            }

            var placeholderCoordinates = _transformSystem.GetMapCoordinates((placeholderUid, placeholderTransform));
            if (placeholderCoordinates.MapId != entityCoordinates.MapId)
                continue;

            var distance = Vector2.Distance(placeholderCoordinates.Position, entityCoordinates.Position);
            if (distance >= nearestDistance)
                continue;

            nearestDistance = distance;
            nearestPlaceholder = placeholderUid;
        }

        if (nearestPlaceholder is { } supersededUid)
            _tilePlaceholderSystem.Supersede(supersededUid);
    }
}
