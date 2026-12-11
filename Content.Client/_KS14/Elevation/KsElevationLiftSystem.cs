using System.Numerics;
using Content.Client._KS14.ZLevel;
using Content.Client.Jittering;
using Content.Shared._KS14.Elevation;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Collections;

namespace Content.Client._KS14.Elevation;

/// <summary>
///     The first half of drawing a raised entity up the screen: takes the lift off its sprite's offset before each tick
///         (<see cref="TakeOffLifts"/>, from <c>KsEntryPoint</c>) and before the animation player writes the offset, so
///         everything else only ever sees the offset without it. <see cref="KsElevationLiftApplySystem"/> lays the lift
///         again just before the frame is drawn.
/// </summary>
/// <remarks>
///     Systems that save the offset during a tick and put it back later (a jitter, a stamina sway) would otherwise save
///         the lift with it: drawn twice as high while it lasts, and left that high for good if they put it back after
///         the mob was off the table and the lift gone.
/// </remarks>
public sealed partial class KsElevationLiftSystem : EntitySystem
{
    [Dependency] private SpriteSystem _spriteSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(KsZLevelTransitSpriteSystem));
        UpdatesBefore.Add(typeof(AnimationPlayerSystem));
        UpdatesOutsidePrediction = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        TakeOffLifts();
    }

    /// <summary>
    ///     Takes every lift off its sprite's offset. Run before each tick, and before each frame's animations.
    /// </summary>
    public void TakeOffLifts()
    {
        var query = AllEntityQuery<KsElevationLiftComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var liftComponent, out var spriteComponent))
        {
            TakeOff((uid, liftComponent, spriteComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnLiftShutdown(Entity<KsElevationLiftComponent> entity, ref ComponentShutdown args)
    {
        if (_spriteQuery.TryComp(entity, out var spriteComponent))
            TakeOff((entity.Owner, entity.Comp, spriteComponent));
    }

    private void TakeOff(Entity<KsElevationLiftComponent, SpriteComponent> entity)
    {
        var (uid, liftComponent, spriteComponent) = entity;
        if (liftComponent.AppliedOffset == Vector2.Zero)
            return;

        // Otherwise something set it since, to a value without the lift.
        if (spriteComponent.Offset == liftComponent.LiftedOffset)
            _spriteSystem.SetOffset((uid, spriteComponent), spriteComponent.Offset - liftComponent.AppliedOffset);

        liftComponent.AppliedOffset = Vector2.Zero;
    }
}

/// <summary>
///     The second half of drawing a raised entity up the screen (<see cref="KsElevationLiftSystem"/>): eases its lift
///         towards its height and adds it to its sprite's offset, after the animation player, turned so it points up the
///         screen however the sprite and the eye are turned.
/// </summary>
public sealed partial class KsElevationLiftApplySystem : EntitySystem
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<KsElevationComponent> _elevationQuery = default!;

    /// <summary>
    ///     How fast the lift eases to a new height, in pixels a second: stepping onto a table rises over a few frames
    ///         rather than popping up.
    /// </summary>
    private const float LiftSpeed = 64f;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(AnimationPlayerSystem));
        UpdatesAfter.Add(typeof(JitteringSystem)); // which puts a saved offset back on the frame a jitter ends
        UpdatesBefore.Add(typeof(KsZLevelTransitSpriteLiftSystem));
        UpdatesOutsidePrediction = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        var eyeRotation = _eyeManager.CurrentEye.Rotation;
        var lowered = new ValueList<EntityUid>();

        var query = AllEntityQuery<KsElevationLiftComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var liftComponent, out var spriteComponent, out var transformComponent))
        {
            var targetHeight = _elevationQuery.CompOrNull(uid)?.Height ?? 0f;
            liftComponent.Height = MoveTowards(liftComponent.Height, targetHeight, LiftSpeed * frameTime);
            if (liftComponent.Height <= 0f)
            {
                lowered.Add(uid);
                continue;
            }

            var offset = new Vector2(0f, liftComponent.Height / EyeManager.PixelsPerMeter);
            if (!spriteComponent.NoRotation)
            {
                // As SpriteSystem.RenderSprite turns the sprite: by its world rotation, less the cardinal it snaps to,
                //      then by the eye.
                var screenRotation = _transformSystem.GetWorldRotation(transformComponent) + eyeRotation;
                if (spriteComponent.SnapCardinals)
                    screenRotation -= screenRotation.Reduced().FlipPositive().RoundToCardinalAngle();

                offset = (-screenRotation).RotateVec(offset);
            }

            _spriteSystem.SetOffset((uid, spriteComponent), spriteComponent.Offset + offset);
            liftComponent.AppliedOffset = offset;
            liftComponent.LiftedOffset = spriteComponent.Offset;
        }

        foreach (var uid in lowered)
            RemComp<KsElevationLiftComponent>(uid);
    }

    private static float MoveTowards(float current, float target, float maxDelta)
    {
        return current < target
            ? MathF.Min(current + maxDelta, target)
            : MathF.Max(current - maxDelta, target);
    }
}
