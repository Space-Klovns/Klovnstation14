using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.RayCollision;

// What an entity is about to collide with.
public sealed partial class KsRayCollisionSystem
{
    /// <summary>
    ///     Half the side of the box about an entity's middle that is looked in for what it starts a flight inside.
    /// </summary>
    private const float StartOverlapExtent = 0.005f;

    /// <summary>
    ///     What an entity's middle is in at the start of its flight: scratch for <see cref="TryGetStartOverlap"/>.
    /// </summary>
    private readonly HashSet<EntityUid> _startOverlaps = new();

    /// <summary>
    ///     The entity being swept, its body and fixture, for <see cref="_isIgnored"/>: one delegate for every cast, not one a cast.
    /// </summary>
    private Entity<KsRayCollisionComponent, PhysicsComponent>? _sweeping;

    private Fixture? _sweepingFixture;

    private Func<EntityUid, bool> _isIgnored = default!;

    /// <summary>
    ///     The first thing <paramref name="entity"/> collides with going <paramref name="step"/> from
    ///         <paramref name="origin"/> with its <paramref name="fixture"/>, and where along the way it does. Moves nothing.
    /// </summary>
    private bool TryFindHitAhead(Entity<KsRayCollisionComponent, PhysicsComponent, TransformComponent> entity,
        Fixture fixture,
        Vector2 origin,
        Vector2 step,
        out EntityUid hitUid,
        out Vector2 point)
    {
        var (uid, rayCollisionComponent, physicsComponent, transformComponent) = entity;
        point = origin;

        _sweeping = (uid, rayCollisionComponent, physicsComponent);
        _sweepingFixture = fixture;

        // Until it flies, each look finds one of what it starts inside, until none is left.
        hitUid = default;
        var startsInside = !rayCollisionComponent.Flying && TryGetStartOverlap(transformComponent.MapID, origin, out hitUid);
        EntityUid? nearestUid = null;
        var fraction = 1f;
        if (!startsInside)
        {
            rayCollisionComponent.Flying = true;
            nearestUid = FindNearest(rayCollisionComponent, fixture, transformComponent.MapID, origin, step, out fraction);
        }

        _sweeping = null;
        _sweepingFixture = null;

        if (startsInside)
            return true;

        // What it would collide with that the ray can't see: the hit so far stands unless an answer is nearer.
        var lookAhead = new KsRayCollisionLookAheadEvent(transformComponent.MapID, origin, step, fraction, nearestUid);
        RaiseLocalEvent(uid, ref lookAhead);

        if (lookAhead.HitUid is not { } lookAheadHitUid)
            return false;

        hitUid = lookAheadHitUid;
        point = origin + step * MathF.Max(0f, lookAhead.Fraction - ContactMargin / step.Length());
        return true;
    }

    /// <summary>
    ///     The nearest thing a ray along <paramref name="step"/> finds, or what the entity being swept was aimed at, if that
    ///         is nearer and no ray could find it.
    /// </summary>
    /// <param name="fraction">How far along <paramref name="step"/> it is, as a fraction of it: 1 if there is nothing.</param>
    private EntityUid? FindNearest(KsRayCollisionComponent component, Fixture fixture, MapId mapId, Vector2 origin, Vector2 step, out float fraction)
    {
        var result = _rayCastSystem.CastRayClosest(mapId,
            origin,
            step,
            new QueryFilter
            {
                LayerBits = fixture.CollisionLayer,
                MaskBits = fixture.CollisionMask,
                IsIgnored = _isIgnored,
            });

        fraction = result.Hit ? result.Results[0].Fraction : 1f;
        if (TryGetAimedAtFraction(component, mapId, origin, step, out var aimedAtFraction) && aimedAtFraction < fraction)
        {
            fraction = aimedAtFraction;
            return component.AimedAt;
        }

        return result.Hit ? result.Results[0].Entity : null;
    }

    /// <summary>
    ///     Something the entity being swept collides with whose fixture its middle, at <paramref name="origin"/>, is already
    ///         inside: what a ray from there would never find, starting inside it.
    /// </summary>
    private bool TryGetStartOverlap(MapId mapId, Vector2 origin, out EntityUid overlapUid)
    {
        overlapUid = default;

        _startOverlaps.Clear();
        _entityLookupSystem.GetEntitiesIntersecting(mapId,
            Box2.CenteredAround(origin, new Vector2(StartOverlapExtent * 2f)),
            _startOverlaps,
            LookupFlags.Dynamic | LookupFlags.Static);

        foreach (var candidateUid in _startOverlaps)
        {
            if (IsIgnored(candidateUid))
                continue;

            overlapUid = candidateUid;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     How far along <paramref name="step"/> from <paramref name="origin"/>, as a fraction of it, the entity being swept
    ///         meets what it was aimed at, if that has its collision switched off for being asleep and would be collided
    ///         with otherwise. One whose collision is on is the ray's to find.
    /// </summary>
    private bool TryGetAimedAtFraction(KsRayCollisionComponent component, MapId mapId, Vector2 origin, Vector2 step, out float fraction)
    {
        fraction = default;

        if (component.AimedAt is not { } aimedAtUid ||
            !_physicsQuery.TryComp(aimedAtUid, out var aimedAtBody) ||
            aimedAtBody.CanCollide ||
            !_collisionWakeQuery.TryComp(aimedAtUid, out var collisionWakeComponent) ||
            !collisionWakeComponent.Enabled ||
            _sweepingFixture is not { } fixture ||
            GetHardFixture(aimedAtUid, fixture) is not { } aimedAtFixture)
            return false;

        var aimedAtTransform = Transform(aimedAtUid);
        if (aimedAtTransform.MapID != mapId)
            return false;

        // Its bounds stand in for its shape: near enough for something aimed at it.
        var (aimedAtPosition, aimedAtRotation) = _transformSystem.GetWorldPositionRotation(aimedAtTransform);
        var bounds = aimedAtFixture.Shape.ComputeAABB(new Robust.Shared.Physics.Transform(aimedAtPosition, (float)aimedAtRotation.Theta), 0);
        if (!TryGetSegmentBoxFraction(origin, step, bounds, out fraction))
            return false;

        return !IsIgnored(aimedAtUid, evenWithCollisionOff: true);
    }

    /// <summary>
    ///     How far along <paramref name="step"/> from <paramref name="origin"/>, as a fraction of it, the segment enters
    ///         <paramref name="box"/>: zero if it starts inside.
    /// </summary>
    private static bool TryGetSegmentBoxFraction(Vector2 origin, Vector2 step, Box2 box, out float fraction)
    {
        var enter = 0f;
        var exit = 1f;
        fraction = 0f;

        if (!ClipAxis(origin.X, step.X, box.Left, box.Right, ref enter, ref exit) ||
            !ClipAxis(origin.Y, step.Y, box.Bottom, box.Top, ref enter, ref exit))
            return false;

        fraction = enter;
        return true;
    }

    private static bool ClipAxis(float origin, float step, float min, float max, ref float enter, ref float exit)
    {
        if (MathF.Abs(step) < 1e-6f)
            return origin >= min && origin <= max;

        var first = (min - origin) / step;
        var second = (max - origin) / step;
        if (first > second)
            (first, second) = (second, first);

        enter = MathF.Max(enter, first);
        exit = MathF.Min(exit, second);
        return enter <= exit;
    }

    private bool IsIgnored(EntityUid otherUid) => IsIgnored(otherUid, evenWithCollisionOff: false);

    /// <summary>
    ///     What the entity being swept would not collide with: itself, what it already has, and anything a
    ///         <see cref="PreventCollideEvent"/> either way cancels, raised as physics raises it.
    /// </summary>
    /// <param name="evenWithCollisionOff">Whether one with its collision switched off is still collided with.</param>
    private bool IsIgnored(EntityUid otherUid, bool evenWithCollisionOff)
    {
        if (_sweeping is not { } sweeping || _sweepingFixture is not { } fixture)
            return true;

        if (otherUid == sweeping.Owner || IsSwept(sweeping.Comp1, otherUid))
            return true;

        if (!_physicsQuery.TryComp(otherUid, out var otherBody) ||
            !otherBody.CanCollide && !evenWithCollisionOff ||
            GetHardFixture(otherUid, fixture) is not { } otherFixture)
            return true;

        var ours = new PreventCollideEvent(sweeping.Owner, otherUid, sweeping.Comp2, otherBody, fixture, otherFixture);
        RaiseLocalEvent(sweeping.Owner, ref ours);
        if (ours.Cancelled)
            return true;

        var theirs = new PreventCollideEvent(otherUid, sweeping.Owner, otherBody, sweeping.Comp2, otherFixture, fixture);
        RaiseLocalEvent(otherUid, ref theirs);
        return theirs.Cancelled;
    }

    /// <summary>
    ///     The hard fixture of <paramref name="otherUid"/> that <paramref name="fixture"/> collides with: the one a contact
    ///         would be made with.
    /// </summary>
    private Fixture? GetHardFixture(EntityUid otherUid, Fixture fixture)
    {
        if (!_fixturesQuery.TryComp(otherUid, out var fixturesComponent))
            return null;

        foreach (var otherFixture in fixturesComponent.Fixtures.Values)
        {
            if (otherFixture.Hard &&
                ((otherFixture.CollisionLayer & fixture.CollisionMask) != 0 || (otherFixture.CollisionMask & fixture.CollisionLayer) != 0))
                return otherFixture;
        }

        return null;
    }
}
