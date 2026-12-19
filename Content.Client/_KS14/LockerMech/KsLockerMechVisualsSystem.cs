using Content.Shared._KS14.LockerMech;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Timing;

namespace Content.Client._KS14.LockerMech;

/// <summary>
///     Tips the locker mech's sprite over onto its side when it topples, and stands it back up as its pilot recovers.
/// </summary>
public sealed partial class KsLockerMechVisualsSystem : EntitySystem
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;

    private static readonly Angle ToppledAngle = Angle.FromDegrees(90);

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // The remainder keeps the motion smooth between ticks instead of stepping at the tick rate.
        var curTime = _gameTiming.CurTime + _gameTiming.TickRemainder;
        var eqe = EntityQueryEnumerator<KsLockerMechComponent, SpriteComponent>();

        while (eqe.MoveNext(out var uid, out var lockerMechComponent, out var spriteComponent))
        {
            var rotation = GetRotation(lockerMechComponent, curTime);
            if (spriteComponent.Rotation != rotation)
                _spriteSystem.SetRotation((uid, spriteComponent), rotation);
        }
    }

    private Angle GetRotation(KsLockerMechComponent component, TimeSpan curTime)
    {
        if (component.ToppledAt is not { } toppledAt)
            return Angle.Zero;

        var elapsed = curTime - toppledAt;
        var remaining = component.Recovery - elapsed;
        if (remaining <= TimeSpan.Zero)
            return Angle.Zero;

        // Falls faster and faster, then is upright again by the time the pilot can move.
        var fallen = GetFraction(elapsed, component.FallTime);
        var tilt = MathF.Min(fallen * fallen, GetFraction(remaining, component.RiseTime));

        // The sprite doesn't turn with the mech, so which side it falls to depends on how the viewer sees the fall.
        // Negative is clockwise: falling rightwards.
        var screenDirection = _eyeManager.CurrentEye.Rotation.RotateVec(component.ToppleDirection.ToVec());
        return screenDirection.X < -0.01f ? ToppledAngle * tilt : -ToppledAngle * tilt;
    }

    private static float GetFraction(TimeSpan time, TimeSpan duration)
    {
        return duration <= TimeSpan.Zero
            ? 1f
            : Math.Clamp((float)(time.TotalSeconds / duration.TotalSeconds), 0f, 1f);
    }
}
