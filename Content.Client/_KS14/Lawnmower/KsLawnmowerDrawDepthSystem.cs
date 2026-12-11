using Content.Client._KS14.SpriteDepth;
using Content.Shared._KS14.Lawnmower;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Lawnmower;

/// <summary>
///     Draws a mower facing north, its seat back to the screen, under its rider; its sprite's own depth, over mobs, keeps
///         the rider down in it every other way. A contributor to <see cref="KsDrawDepthSystem"/>.
/// </summary>
public sealed partial class KsLawnmowerDrawDepthSystem : EntitySystem
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private KsDrawDepthSystem _drawDepthSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    // The eye rotation the mowers' depths were last worked out for.
    private Angle _lastEyeRotation;

    // The eye turns with no event: a mower's side of the screen changes without it having moved.
    public override void FrameUpdate(float frameTime)
    {
        var eyeRotation = _eyeManager.CurrentEye.Rotation;
        if (eyeRotation == _lastEyeRotation)
            return;

        _lastEyeRotation = eyeRotation;
        var query = EntityQueryEnumerator<KsLawnmowerComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out _, out _))
        {
            _drawDepthSystem.Refresh(uid);
        }
    }

    [SubscribeLocalEvent]
    private void OnKsGetDrawDepth(Entity<KsLawnmowerComponent> entity, ref KsGetDrawDepthEvent args)
    {
        if (GetScreenDirection(entity) == Direction.North)
            args.LimitBelow((int)DrawDepth.Mobs - 1);
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsLawnmowerComponent> entity, ref ComponentStartup args)
    {
        _drawDepthSystem.Refresh(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnMove(Entity<KsLawnmowerComponent> entity, ref MoveEvent args)
    {
        // Rotation of the eye is followed in FrameUpdate.
        var eyeRotation = _eyeManager.CurrentEye.Rotation;
        if ((args.OldRotation + eyeRotation).GetCardinalDir() != (args.NewRotation + eyeRotation).GetCardinalDir())
            _drawDepthSystem.Refresh(entity.Owner);
    }

    private Direction GetScreenDirection(EntityUid uid)
    {
        return (_transformSystem.GetWorldRotation(uid) + _eyeManager.CurrentEye.Rotation).GetCardinalDir();
    }
}
