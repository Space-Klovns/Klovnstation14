using System.Numerics;
using Content.Client.Jittering;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Collections;

namespace Content.Client._KS14.Sprite;

/// <summary>
///     Displaces or scales sprites for the frame only (<see cref="KsSpriteFrameOffsetComponent"/>): a mob raised on
///         a table, a faller drawn where the z-level above would draw it, a climber shrinking into a hatch. The first
///         half takes every displacement off the sprite's offset before each tick (<see cref="TakeOffAll"/>, from
///         <c>KsEntryPoint</c>) and before the animation player writes the offset, so everything else only ever sees
///         the offset without it. <see cref="KsSpriteFrameOffsetApplySystem"/> adds it again just before the frame is
///         drawn.
/// </summary>
/// <remarks>
///     <para>
///         Systems that save the offset during a tick and put it back later (a jitter, a stamina sway) would otherwise
///             save the displacement with it: drawn displaced twice while it lasts, and left displaced for good if they
///             put it back once the displacement was gone.
///     </para>
///     <para>
///         A source sets its part with <see cref="SetContribution"/> any time before the apply system runs: in a
///             <c>FrameUpdate</c> ordered before <see cref="KsSpriteFrameOffsetApplySystem"/>, or in a tick.
///     </para>
/// </remarks>
public sealed partial class KsSpriteFrameOffsetSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;

    [Dependency] private EntityQuery<KsSpriteFrameOffsetComponent> _frameOffsetQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesBefore.Add(typeof(AnimationPlayerSystem));
        UpdatesOutsidePrediction = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        TakeOffAll();
    }

    /// <summary>
    ///     Sets what <paramref name="source"/> displaces <paramref name="uid"/>'s sprite by from the next frame on, in the
    ///         sprite's own frame; zero for nothing.
    /// </summary>
    public void SetContribution(EntityUid uid, KsSpriteFrameOffset source, Vector2 offset)
    {
        if (offset == Vector2.Zero)
        {
            if (_frameOffsetQuery.TryComp(uid, out var frameOffsetComponent))
                frameOffsetComponent.Contributions.Remove(source);

            return;
        }

        if (!_spriteQuery.HasComp(uid))
            return;

        EnsureComp<KsSpriteFrameOffsetComponent>(uid).Contributions[source] = offset;
    }

    /// <summary>
    ///     What <paramref name="source"/> displaces <paramref name="uid"/>'s sprite by, in the sprite's own frame; zero for
    ///         nothing.
    /// </summary>
    public Vector2 GetContribution(EntityUid uid, KsSpriteFrameOffset source)
    {
        return _frameOffsetQuery.TryComp(uid, out var frameOffsetComponent) &&
               frameOffsetComponent.Contributions.TryGetValue(source, out var offset)
            ? offset
            : Vector2.Zero;
    }

    /// <summary>
    ///     The offset, in the sprite's own frame, that draws <paramref name="entity"/>'s sprite <paramref name="pixels"/> up
    ///         the screen however the sprite and the eye are turned.
    /// </summary>
    public Vector2 GetScreenUpOffset(Entity<SpriteComponent, TransformComponent> entity, float pixels, Angle eyeRotation)
    {
        var (_, spriteComponent, transformComponent) = entity;
        var offset = new Vector2(0f, pixels / EyeManager.PixelsPerMeter);
        if (spriteComponent.NoRotation)
            return offset;

        // As SpriteSystem.RenderSprite turns the sprite: by its world rotation, less the cardinal it snaps to, then by
        //     the eye.
        var screenRotation = _transformSystem.GetWorldRotation(transformComponent) + eyeRotation;
        if (spriteComponent.SnapCardinals)
            screenRotation -= screenRotation.Reduced().FlipPositive().RoundToCardinalAngle();

        return (-screenRotation).RotateVec(offset);
    }

    /// <summary>
    ///     Sets what <paramref name="source"/> multiplies <paramref name="uid"/>'s sprite scale by from the next frame on;
    ///         one for nothing.
    /// </summary>
    public void SetScaleContribution(EntityUid uid, KsSpriteFrameOffset source, Vector2 multiplier)
    {
        if (multiplier == Vector2.One)
        {
            if (_frameOffsetQuery.TryComp(uid, out var frameOffsetComponent))
                frameOffsetComponent.ScaleContributions.Remove(source);

            return;
        }

        if (!_spriteQuery.HasComp(uid))
            return;

        EnsureComp<KsSpriteFrameOffsetComponent>(uid).ScaleContributions[source] = multiplier;
    }

    /// <summary>
    ///     Takes every displacement off its sprite's offset. Run before each tick, and before each frame's animations.
    /// </summary>
    public void TakeOffAll()
    {
        var query = AllEntityQuery<KsSpriteFrameOffsetComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var frameOffsetComponent, out var spriteComponent))
        {
            TakeOff((uid, frameOffsetComponent, spriteComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnFrameOffsetShutdown(Entity<KsSpriteFrameOffsetComponent> entity, ref ComponentShutdown args)
    {
        if (_spriteQuery.TryComp(entity, out var spriteComponent))
            TakeOff((entity.Owner, entity.Comp, spriteComponent));
    }

    private void TakeOff(Entity<KsSpriteFrameOffsetComponent, SpriteComponent> entity)
    {
        var (uid, frameOffsetComponent, spriteComponent) = entity;
        if (frameOffsetComponent.UnscaledScale is { } unscaledScale)
        {
            // As below: a scale something else set since is kept.
            if (spriteComponent.Scale == frameOffsetComponent.AppliedSpriteScale)
                _spriteSystem.SetScale((uid, spriteComponent), unscaledScale);

            frameOffsetComponent.UnscaledScale = null;
        }

        if (frameOffsetComponent.Applied == Vector2.Zero)
            return;

        // Otherwise something set it since, to a value without the displacement.
        if (spriteComponent.Offset == frameOffsetComponent.AppliedSpriteOffset)
            _spriteSystem.SetOffset((uid, spriteComponent), spriteComponent.Offset - frameOffsetComponent.Applied);

        frameOffsetComponent.Applied = Vector2.Zero;
    }
}

/// <summary>
///     The second half of <see cref="KsSpriteFrameOffsetSystem"/>: adds each sprite's displacements to its offset, after
///         the animation player and everything else that writes the offset in a frame.
/// </summary>
public sealed partial class KsSpriteFrameOffsetApplySystem : EntitySystem
{
    [Dependency] private SpriteSystem _spriteSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(AnimationPlayerSystem));
        UpdatesAfter.Add(typeof(JitteringSystem)); // which puts a saved offset back on the frame a jitter ends
        UpdatesOutsidePrediction = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        var unused = new ValueList<EntityUid>();

        var query = AllEntityQuery<KsSpriteFrameOffsetComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var frameOffsetComponent, out var spriteComponent))
        {
            if (frameOffsetComponent.Contributions.Count == 0 && frameOffsetComponent.ScaleContributions.Count == 0)
            {
                // Taken off before the animations; nothing left to add.
                if (frameOffsetComponent.Applied == Vector2.Zero && frameOffsetComponent.UnscaledScale == null)
                    unused.Add(uid);

                continue;
            }

            ApplyOffset((uid, frameOffsetComponent, spriteComponent));
            ApplyScale((uid, frameOffsetComponent, spriteComponent));
        }

        foreach (var uid in unused)
            RemComp<KsSpriteFrameOffsetComponent>(uid);
    }

    private void ApplyOffset(Entity<KsSpriteFrameOffsetComponent, SpriteComponent> entity)
    {
        var (uid, frameOffsetComponent, spriteComponent) = entity;
        if (frameOffsetComponent.Contributions.Count == 0)
            return;

        var offset = Vector2.Zero;
        foreach (var contribution in frameOffsetComponent.Contributions.Values)
            offset += contribution;

        _spriteSystem.SetOffset((uid, spriteComponent), spriteComponent.Offset + offset);
        frameOffsetComponent.Applied = offset;
        frameOffsetComponent.AppliedSpriteOffset = spriteComponent.Offset;
    }

    private void ApplyScale(Entity<KsSpriteFrameOffsetComponent, SpriteComponent> entity)
    {
        var (uid, frameOffsetComponent, spriteComponent) = entity;
        if (frameOffsetComponent.ScaleContributions.Count == 0)
            return;

        var multiplier = Vector2.One;
        foreach (var contribution in frameOffsetComponent.ScaleContributions.Values)
            multiplier *= contribution;

        frameOffsetComponent.UnscaledScale = spriteComponent.Scale;
        _spriteSystem.SetScale((uid, spriteComponent), spriteComponent.Scale * multiplier);
        frameOffsetComponent.AppliedSpriteScale = spriteComponent.Scale;
    }
}
