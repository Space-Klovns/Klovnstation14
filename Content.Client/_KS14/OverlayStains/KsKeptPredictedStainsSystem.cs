using Content.Shared._KS14.OverlayStains;
using Robust.Shared.Timing;

namespace Content.Client._KS14.OverlayStains;

/// <summary>
///     Keeps the stains this client predicted (<see cref="KsKeptPredictedStainsComponent"/>) until the server's take their
///         place, or it is clear that none are coming.
/// </summary>
public sealed partial class KsKeptPredictedStainsSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;

    /// <summary>
    ///     How long a kept stain waits for the server's.
    /// </summary>
    private static readonly TimeSpan KeptStainLifetime = TimeSpan.FromSeconds(1.5);

    /// <summary>
    ///     How far from the stained entity the server's stain may be on another one instead: the thing that was hit was not
    ///         quite in the same place on each side, so its blood may have reached the next wall along.
    /// </summary>
    private const float SupersedeDistance = 1f;

    private readonly HashSet<Entity<StainedComponent>> _nearbyStainedEntities = new();

    [SubscribeLocalEvent]
    private void OnKsKeptStainPredicted(Entity<StainableComponent> entity, ref KsKeptStainPredictedEvent args)
    {
        EnsureComp<KsKeptPredictedStainsComponent>(entity.Owner).Stains.Add(new KsKeptPredictedStain(args.Stain, _gameTiming.CurTime + KeptStainLifetime));
    }

    /// <remarks>
    ///     The server's stains are looked for every tick rather than when their state arrives, so one that was there before
    ///         the prediction is found too. A tick's systems run after its states are applied and before anything is
    ///         drawn, so the two are never drawn together.
    /// </remarks>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        var expire = _gameTiming.IsFirstTimePredicted;

        var query = EntityQueryEnumerator<KsKeptPredictedStainsComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var keptComponent, out var transformComponent))
        {
            if (keptComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            _nearbyStainedEntities.Clear();
            _entityLookupSystem.GetEntitiesInRange(transformComponent.Coordinates, SupersedeDistance, _nearbyStainedEntities);

            keptComponent.Stains.RemoveAll(kept => expire && kept.ExpiresAt <= now || IsServed(kept.Stain));

            if (keptComponent.Stains.Count == 0)
                RemCompDeferred(uid, keptComponent);
        }
    }

    /// <summary>
    ///     Whether the server's stain of the same hit is on any of <see cref="_nearbyStainedEntities"/>.
    /// </summary>
    /// <remarks>
    ///     A stain's turn is rolled for the hit and the wall, and its colour's alpha for the hit. So the same turn is the
    ///         same hit on the same wall, whatever colour or side of it each saw, and the same colour is the same hit
    ///         on whichever wall it reached.
    /// </remarks>
    private bool IsServed(StainData keptStain)
    {
        foreach (var stainedEntity in _nearbyStainedEntities)
        {
            foreach (var serverStain in stainedEntity.Comp.Stains)
            {
                if (serverStain.Rotation == keptStain.Rotation || serverStain.Color == keptStain.Color)
                    return true;
            }
        }

        return false;
    }
}
