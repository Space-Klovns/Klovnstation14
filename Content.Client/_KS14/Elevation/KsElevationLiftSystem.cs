using System.Numerics;
using Content.Client._KS14.Sprite;
using Content.Shared._KS14.Elevation;
using Content.Shared.Mobs.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Collections;

namespace Content.Client._KS14.Elevation;

/// <summary>
///     Draws a mob on top of a surface raised (an item isn't): eases its lift towards its height and displaces its sprite
///         by it for the frame (<see cref="KsSpriteFrameOffsetSystem"/>), turned so it points up the screen however the
///         sprite and the eye are turned.
/// </summary>
public sealed partial class KsElevationLiftSystem : EntitySystem
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private KsSpriteFrameOffsetSystem _frameOffsetSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<KsElevationComponent> _elevationQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;

    /// <summary>
    ///     How fast the lift eases to a new height, in pixels a second: stepping onto a table rises over a few frames
    ///         rather than popping up.
    /// </summary>
    private const float LiftSpeed = 64f;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesBefore.Add(typeof(KsSpriteFrameOffsetApplySystem));
        UpdatesOutsidePrediction = true;
    }

    [SubscribeLocalEvent]
    private void OnKsElevationChanged(Entity<KsElevationComponent> entity, ref KsElevationChangedEvent args)
    {
        RefreshLift(entity, snap: false);
    }

    /// <summary>
    ///     An entity this client is only now told of (come into view, or after connecting) is already up there, rather
    ///         than seen to climb.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnElevationHandleState(Entity<KsElevationComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        RefreshLift(entity, snap: LifeStage(entity) < EntityLifeStage.Initialized);
    }

    private void RefreshLift(Entity<KsElevationComponent> entity, bool snap)
    {
        // Lowering is FrameUpdate's, which takes the lift away once it has eased down.
        if (entity.Comp.Height <= 0f || !_mobStateQuery.HasComp(entity))
            return;

        if (EnsureComp<KsElevationLiftComponent>(entity, out var liftComponent) || !snap)
            return;

        liftComponent.Height = entity.Comp.Height;
    }

    [SubscribeLocalEvent]
    private void OnLiftShutdown(Entity<KsElevationLiftComponent> entity, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(entity))
            _frameOffsetSystem.SetContribution(entity, KsSpriteFrameOffset.Elevation, Vector2.Zero);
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

            _frameOffsetSystem.SetContribution(uid, KsSpriteFrameOffset.Elevation, offset);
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
