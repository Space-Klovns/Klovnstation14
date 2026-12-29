using System.Numerics;
using Content.Shared._KS14.ClownCar;
using Content.Shared.Movement.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Client._KS14.ClownCar;

/// <summary>
///     Client-side cosmetic squash/stretch of a moving clown car's sprite.
/// </summary>
public sealed partial class KsClownCarBounceSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;

    [Dependency] private EntityQuery<KsClownCarBounceComponent> _bounceQuery = default!;
    [Dependency] private EntityQuery<KsClownCarComponent> _carQuery = default!;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // Cars that are no longer ones.
        var bouncingQuery = EntityQueryEnumerator<KsClownCarBounceComponent>();
        while (bouncingQuery.MoveNext(out var bouncingUid, out var bouncingComponent))
        {
            if (!_carQuery.HasComp(bouncingUid))
                RemCompDeferred(bouncingUid, bouncingComponent);
        }

        var query = EntityQueryEnumerator<KsClownCarComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var car, out var sprite))
        {
            if (!IsMoving(uid, car))
            {
                RemComp<KsClownCarBounceComponent>(uid);
                continue;
            }

            if (!_bounceQuery.TryComp(uid, out var bounceComponent))
            {
                bounceComponent = AddComp<KsClownCarBounceComponent>(uid);
                bounceComponent.OriginalScale = sprite.Scale;
            }

            var original = bounceComponent.OriginalScale;
            var phase = (float) _gameTiming.CurTime.TotalSeconds * car.MoveBounceFrequency * MathF.Tau;
            var wave = MathF.Sin(phase) * car.MoveBounceAmplitude;
            _spriteSystem.SetScale((uid, sprite),
                new Vector2(original.X * (1f + wave), original.Y * (1f - wave)));
        }
    }

    private bool IsMoving(EntityUid uid, KsClownCarComponent car)
    {
        if (car.Driver == null)
            return false;

        if (TryComp<InputMoverComponent>(uid, out var mover) && mover.HasDirectionalMovement)
            return true;

        return TryComp<PhysicsComponent>(uid, out var physics) &&
               physics.LinearVelocity.LengthSquared() > 0.01f;
    }

    [SubscribeLocalEvent]
    private void OnBounceShutdown(Entity<KsClownCarBounceComponent> entity, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(entity.Owner, out var spriteComponent))
            _spriteSystem.SetScale((entity.Owner, spriteComponent), entity.Comp.OriginalScale);
    }
}
