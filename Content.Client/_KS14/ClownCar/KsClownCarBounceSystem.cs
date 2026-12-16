using System.Collections.Generic;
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

    private readonly Dictionary<EntityUid, Vector2> _originalScales = new();
    private readonly List<EntityUid> _staleScales = new();

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        _staleScales.Clear();
        foreach (var uid in _originalScales.Keys)
        {
            if (TerminatingOrDeleted(uid) || !HasComp<KsClownCarComponent>(uid))
                _staleScales.Add(uid);
        }

        foreach (var uid in _staleScales)
            RestoreScale(uid);

        var query = EntityQueryEnumerator<KsClownCarComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var car, out var sprite))
        {
            if (!IsMoving(uid, car))
            {
                RestoreScale(uid);
                continue;
            }

            if (!_originalScales.TryGetValue(uid, out var original))
            {
                original = sprite.Scale;
                _originalScales[uid] = original;
            }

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

    private void RestoreScale(EntityUid uid)
    {
        if (!_originalScales.Remove(uid, out var original))
            return;

        if (TryComp<SpriteComponent>(uid, out var sprite))
            _spriteSystem.SetScale((uid, sprite), original);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _originalScales.Clear();
    }
}
