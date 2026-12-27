using System.Numerics;
using Content.Shared._KS14.Sprite;
using Content.Shared._KS14.ZLevel.Physics;
using Content.Shared.Stealth.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Sprite;

/// <summary>
///     Plays <see cref="KsSpriteTransition"/>s: a client-side copy of the sprite departs from where it was, and the
///         sprite itself arrives where it is. Everything it changes on a real sprite is
///         <see cref="KsSpriteFrameOffsetSystem"/>'s, so the sprite's own offset and scale are never touched.
/// </summary>
public sealed partial class KsSpriteTransitionSystem : KsSharedSpriteTransitionSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsSpriteFrameOffsetSystem _frameOffsetSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;

    [Dependency] private EntityQuery<KsPredictedSpriteTransitionComponent> _predictedQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<StealthComponent> _stealthQuery = default!;
    [Dependency] private EntityQuery<KsZLevelTransitComponent> _zLevelTransitQuery = default!;

    /// <summary>
    ///     How long after a predicted move the server's word of it is still taken to be about that move.
    /// </summary>
    private static readonly TimeSpan EchoTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     How far apart, in tiles, the client's and the server's start of a move may be for them to be the same one.
    /// </summary>
    private const float EchoDistance = 0.5f;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesBefore.Add(typeof(KsSpriteFrameOffsetApplySystem));
    }

    public override void PlayMove(EntityUid uid, KsSpriteOrigin from, KsSpriteTransition? departure, KsSpriteTransition? arrival)
    {
        if ((departure == null && arrival == null) || !_gameTiming.IsFirstTimePredicted)
            return;

        var move = new KsPredictedSpriteMove(from.Coordinates, _gameTiming.RealTime + EchoTimeout);
        EnsureComp<KsPredictedSpriteTransitionComponent>(uid).Moves.Add(move);
        Play(uid, from, departure, arrival);
    }

    [SubscribeNetworkEvent]
    private void OnKsSpriteTransition(KsSpriteTransitionEvent ev)
    {
        if (!TryGetEntity(ev.NetEntity, out var uid))
            return;

        var from = new KsSpriteOrigin(GetCoordinates(ev.From), ev.FromRotation);
        if (!TryTakePrediction(uid.Value, from.Coordinates))
            Play(uid.Value, from, ev.Departure, ev.Arrival);
    }

    /// <summary>
    ///     Whether a move from <paramref name="from"/> is one this client predicted, which is then no longer expected.
    ///         A prediction the server refused is left to run out, and hides no move from elsewhere.
    /// </summary>
    private bool TryTakePrediction(EntityUid uid, EntityCoordinates from)
    {
        if (!_predictedQuery.TryComp(uid, out var predictedComponent))
            return false;

        var moves = predictedComponent.Moves;
        moves.RemoveAll(move => move.Deadline < _gameTiming.RealTime);
        var index = moves.FindIndex(move => move.From.EntityId == from.EntityId
            && Vector2.DistanceSquared(move.From.Position, from.Position) <= EchoDistance * EchoDistance);
        if (index < 0)
            return false;

        moves.RemoveAt(index);
        return true;
    }

    private void Play(EntityUid uid, KsSpriteOrigin from, KsSpriteTransition? departure, KsSpriteTransition? arrival)
    {
        if (departure != null)
            Depart(uid, from, departure);

        // Falling between z-levels scales the sprite its own way, so it isn't combined with this.
        if (arrival != null && _spriteQuery.HasComp(uid) && !_zLevelTransitQuery.HasComp(uid))
            Start(uid, arrival, arriving: true);
    }

    private void Depart(EntityUid uid, KsSpriteOrigin from, KsSpriteTransition departure)
    {
        // A copy wouldn't have the stealth shader, so it would give away whoever is hidden.
        if (!_spriteQuery.TryComp(uid, out var spriteComponent)
            || !spriteComponent.Visible
            || _stealthQuery.TryComp(uid, out var stealthComponent) && stealthComponent.Enabled
            || !_transformSystem.IsValid(from.Coordinates))
            return;

        // Copy the sprite's own look, not what it is displaced by this frame.
        _frameOffsetSystem.TakeOffAll();

        var copyUid = Spawn(null, from.Coordinates);
        var copySpriteComponent = EnsureComp<SpriteComponent>(copyUid);
        _spriteSystem.CopySprite((uid, spriteComponent), (copyUid, copySpriteComponent));
        // Not lerped: the client would turn the copy there from facing south, and could leave it partway.
        _transformSystem.SetLocalRotationNoLerp(copyUid, from.Rotation);
        Start(copyUid, departure, arriving: false);
    }

    /// <summary>
    ///     Starts over if one is already playing.
    /// </summary>
    private void Start(EntityUid uid, KsSpriteTransition transition, bool arriving)
    {
        var transitionComponent = EnsureComp<KsSpriteTransitionComponent>(uid);
        transitionComponent.Transition = transition;
        transitionComponent.Arriving = arriving;
        transitionComponent.Elapsed = TimeSpan.Zero;
        transitionComponent.BaseAlpha = _spriteQuery.Comp(uid).Color.A;
    }

    public override void FrameUpdate(float frameTime)
    {
        var query = AllEntityQuery<KsSpriteTransitionComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var transitionComponent, out var spriteComponent))
        {
            if (transitionComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            transitionComponent.Elapsed += TimeSpan.FromSeconds(frameTime);
            if (transitionComponent.Elapsed >= transitionComponent.Transition.Duration)
            {
                if (transitionComponent.Arriving)
                    RemCompDeferred(uid, transitionComponent);
                else
                    QueueDel(uid);

                continue;
            }

            Show((uid, transitionComponent, spriteComponent));
        }
    }

    private void Show(Entity<KsSpriteTransitionComponent, SpriteComponent> entity)
    {
        var (uid, transitionComponent, spriteComponent) = entity;
        var transition = transitionComponent.Transition;
        var progress = (float)(transitionComponent.Elapsed / transition.Duration);
        var weight = transitionComponent.Arriving ? 1f - progress : progress;

        _frameOffsetSystem.SetContribution(uid, KsSpriteFrameOffset.Transition, transition.Offset * weight);
        _frameOffsetSystem.SetScaleContribution(uid, KsSpriteFrameOffset.Transition, Vector2.Lerp(Vector2.One, transition.Scale, weight));

        if (transitionComponent.Arriving)
            return;

        var alpha = transitionComponent.BaseAlpha * float.Lerp(1f, transition.Alpha, weight);
        _spriteSystem.SetColor((uid, spriteComponent), spriteComponent.Color.WithAlpha(alpha));
    }

    [SubscribeLocalEvent]
    private void OnTransitionShutdown(Entity<KsSpriteTransitionComponent> entity, ref ComponentShutdown args)
    {
        _frameOffsetSystem.SetContribution(entity.Owner, KsSpriteFrameOffset.Transition, Vector2.Zero);
        _frameOffsetSystem.SetScaleContribution(entity.Owner, KsSpriteFrameOffset.Transition, Vector2.One);
    }

    [SubscribeLocalEvent]
    private void OnSpriteTransitionKsZLevelTransitStarted(Entity<KsSpriteTransitionComponent> entity, ref KsZLevelTransitStartedEvent args)
    {
        RemCompDeferred(entity.Owner, entity.Comp);
    }
}
