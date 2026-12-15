using System.Numerics;
using Content.Client._KS14.PredictedSpawning;
using Content.Shared._KS14.Gathering;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Gathering;

/// <summary>
///     Predicts the visible result of a kept projectile gathering a rock: the rock is hidden and stopped from colliding
///         until its server deletion arrives, and its loot is spawned as a placeholder until the server's loot copy
///         arrives and takes over.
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
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsTilePlaceholderSystem _tilePlaceholderSystem = default!;

    [Dependency] private EntityQuery<KsPredictedGatheredComponent> _gatheredQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        // Before physics so the rock stops colliding before the next step; never from inside the collision handler,
        //      where changing CanCollide would destroy contacts out from under the engine.
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));
        EntityManager.EntityInitialized += OnEntityInitialized;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        EntityManager.EntityInitialized -= OnEntityInitialized;
    }

    public override void MarkKeptGathered(EntityUid gathered)
    {
        if (TerminatingOrDeleted(gathered))
            return;

        if (!_gatheredQuery.TryComp(gathered, out var marker))
        {
            marker = AddComp<KsPredictedGatheredComponent>(gathered);
            marker.SpriteWasVisible = _spriteQuery.TryComp(gathered, out var sprite) && sprite.Visible;
            marker.CollisionWasEnabled = _physicsQuery.TryComp(gathered, out var physics) && physics.CanCollide;
        }

        marker.ExpiryTime = _gameTiming.CurTime + PredictionLifetime;

        if (_spriteQuery.TryComp(gathered, out var spriteComponent))
            _spriteSystem.SetVisible((gathered, spriteComponent), false);
    }

    public override void SpawnKeptLoot(EntProtoId prototype, EntityCoordinates coordinates)
    {
        _tilePlaceholderSystem.Spawn(prototype, coordinates, PredictionLifetime);
    }

    /// <summary>
    ///     Stops further collisions with a marked rock immediately; <see cref="Update"/> turns its body off outside the
    ///         collision handler.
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
                Restore(uid, marker);
                // Deferred while enumerating this component's storage, as the removal would otherwise mutate it.
                RemCompDeferred<KsPredictedGatheredComponent>(uid);
                continue;
            }

            // Re-asserted each tick: a state may put the sprite back before the server's deletion arrives.
            if (_spriteQuery.TryComp(uid, out var spriteComponent) && spriteComponent.Visible)
                _spriteSystem.SetVisible((uid, spriteComponent), false);

            if (marker.CollisionWasEnabled &&
                _physicsQuery.TryComp(uid, out var physicsComponent) &&
                physicsComponent.CanCollide)
            {
                // Not dirtying a networked component from a kept prediction; re-asserted until the entity is gone.
                _physicsSystem.SetCanCollide(uid, false, dirty: false, body: physicsComponent);
            }
        }
    }

    private void Restore(EntityUid uid, KsPredictedGatheredComponent marker)
    {
        if (_spriteQuery.TryComp(uid, out var spriteComponent))
            _spriteSystem.SetVisible((uid, spriteComponent), marker.SpriteWasVisible);

        if (marker.CollisionWasEnabled && _physicsQuery.TryComp(uid, out var physicsComponent) && !physicsComponent.CanCollide)
            _physicsSystem.SetCanCollide(uid, true, dirty: false, body: physicsComponent);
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
