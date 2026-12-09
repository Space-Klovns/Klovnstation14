using System.Numerics;
using Content.Client._KS14.ZLevel;
using Content.Shared._KS14.Elevation;
using Content.Shared.Buckle.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Collections;

namespace Content.Client._KS14.Elevation;

/// <summary>
///     On an entity drawn raised, on this client: how far up it is drawn now, easing towards its
///         <see cref="KsElevationComponent.Height"/>, and what that added to its sprite's offset this frame.
/// </summary>
[RegisterComponent, Access(typeof(KsElevationSystem), typeof(KsElevationLiftSystem), typeof(KsElevationLiftApplySystem))]
public sealed partial class KsElevationLiftComponent : Component
{
    /// <summary>
    ///     How far up it is drawn now, in pixels.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public float Height;

    /// <summary>
    ///     What <see cref="KsElevationLiftApplySystem"/> added to the sprite's offset, taken off again before the next
    ///         frame's animations run.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2 AppliedOffset;
}

/// <summary>
///     The first half of drawing a raised entity up the screen: takes last frame's lift off its sprite's offset before the
///         animation player writes the offset, so an animation of it (a lunge, a jitter) composes with the offset it left
///         rather than with the lift. <see cref="KsElevationLiftApplySystem"/> lays the lift again after.
/// </summary>
/// <remarks>
///     The lift is taken off by subtracting it, not by putting back a saved offset, so a system that set the offset
///         between frames keeps what it set. One that saved the offset between frames saved the lift with it: a jitter
///         that starts on a table is drawn that much higher while it lasts.
/// </remarks>
public sealed partial class KsElevationLiftSystem : EntitySystem
{
    [Dependency] private SpriteSystem _spriteSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(KsZLevelTransitSpriteSystem));
        UpdatesBefore.Add(typeof(AnimationPlayerSystem));
        UpdatesOutsidePrediction = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        var query = AllEntityQuery<KsElevationLiftComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var liftComponent, out var spriteComponent))
        {
            if (liftComponent.AppliedOffset == Vector2.Zero)
                continue;

            _spriteSystem.SetOffset((uid, spriteComponent), spriteComponent.Offset - liftComponent.AppliedOffset);
            liftComponent.AppliedOffset = Vector2.Zero;
        }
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

    [Dependency] private EntityQuery<BuckleComponent> _buckleQuery = default!;
    [Dependency] private EntityQuery<KsElevationComponent> _elevationQuery = default!;
    [Dependency] private EntityQuery<KsStrapLiftComponent> _strapLiftQuery = default!;

    /// <summary>
    ///     How fast the lift eases to a new height, in pixels a second: stepping onto a table rises over a few frames
    ///         rather than popping up.
    /// </summary>
    private const float LiftSpeed = 64f;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(AnimationPlayerSystem));
        UpdatesBefore.Add(typeof(KsZLevelTransitSpriteLiftSystem));
        UpdatesOutsidePrediction = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        var eyeRotation = _eyeManager.CurrentEye.Rotation;
        var lowered = new ValueList<EntityUid>();

        // Riders are lifted from here rather than from buckle events, which a client doesn't see for everyone it sees.
        var strapQuery = AllEntityQuery<KsStrapLiftComponent, StrapComponent>();
        while (strapQuery.MoveNext(out var strapLiftComponent, out var strapComponent))
        {
            if (strapLiftComponent.Height <= 0f)
                continue;

            foreach (var buckledUid in strapComponent.BuckledEntities)
                EnsureComp<KsElevationLiftComponent>(buckledUid);
        }

        var query = AllEntityQuery<KsElevationLiftComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var liftComponent, out var spriteComponent, out var transformComponent))
        {
            var targetHeight = MathF.Max(_elevationQuery.CompOrNull(uid)?.Height ?? 0f, GetStrapLift(uid));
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
        }

        foreach (var uid in lowered)
            RemComp<KsElevationLiftComponent>(uid);
    }

    private float GetStrapLift(EntityUid uid)
    {
        return _buckleQuery.TryComp(uid, out var buckleComponent) &&
               buckleComponent.BuckledTo is { } strapUid &&
               _strapLiftQuery.TryComp(strapUid, out var strapLiftComponent)
            ? strapLiftComponent.Height
            : 0f;
    }

    private static float MoveTowards(float current, float target, float maxDelta)
    {
        return current < target
            ? MathF.Min(current + maxDelta, target)
            : MathF.Max(current - maxDelta, target);
    }
}
