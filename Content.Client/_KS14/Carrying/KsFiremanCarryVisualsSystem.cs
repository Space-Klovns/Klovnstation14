using System.Numerics;
using Content.Client._KS14.Sprite;
using Content.Client._KS14.SpriteDepth;
using Content.Client._KS14.Standing;
using Content.Client.DamageState;
using Content.Shared._KS14.Carrying;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Carrying;

/// <summary>
///     Draws someone carried across their carrier's shoulders: lifted up the screen, and over the carrier while it faces
///         away from the viewer, under it otherwise, so the body hangs behind the carrier's head and arms.
/// </summary>
public sealed partial class KsFiremanCarryVisualsSystem : EntitySystem
{
    /// <summary>
    ///     How far up the screen the carried body is drawn, in pixels: tg's fireman carry, lying.
    /// </summary>
    public const float ShoulderLiftPixels = 12f;

    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsDrawDepthSystem _drawDepthSystem = default!;
    [Dependency] private KsSpriteFrameOffsetSystem _frameOffsetSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<KsBeingCarriedComponent> _carriedQuery = default!;
    [Dependency] private EntityQuery<KsScreenFacingDrawDepthComponent> _screenFacingQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        // The lift is set each frame, so it must be in before the frame's displacements are added to the sprite.
        UpdatesBefore.Add(typeof(KsSpriteFrameOffsetApplySystem));
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsBeingCarriedComponent> carried, ref ComponentStartup args)
    {
        _drawDepthSystem.Refresh(carried.Owner);
    }

    // Raised as the carried component shuts down, so the depth contributor below already gives nothing.
    [SubscribeLocalEvent]
    private void OnKsCarryEnded(Entity<KsBeingCarriedComponent> carried, ref KsCarryEndedEvent args)
    {
        if (TerminatingOrDeleted(carried.Owner))
            return;

        _frameOffsetSystem.SetContribution(carried.Owner, KsSpriteFrameOffset.Carried, Vector2.Zero);
        _drawDepthSystem.Refresh(carried.Owner);
    }

    // The carried body's own base depth moves when they die: lay the limit again over the new one.
    [SubscribeLocalEvent(after: [typeof(DamageStateVisualizerSystem), typeof(KsDownedDrawDepthSystem)])]
    private void OnAppearanceChange(Entity<KsBeingCarriedComponent> carried, ref AppearanceChangeEvent args)
    {
        _drawDepthSystem.Refresh(carried.Owner);
    }

    [SubscribeLocalEvent]
    private void OnCarrierKsScreenFacingChanged(Entity<KsCarryingComponent> carrier, ref KsScreenFacingChangedEvent args)
    {
        RefreshCarried(carrier);
    }

    // The carrier's own depth moved (climbing onto a table, say): lay the carried body's again against it.
    [SubscribeLocalEvent]
    private void OnCarrierKsDrawDepthChanged(Entity<KsCarryingComponent> carrier, ref KsDrawDepthChangedEvent args)
    {
        RefreshCarried(carrier);
    }

    private void RefreshCarried(Entity<KsCarryingComponent> carrier)
    {
        if (_carriedQuery.HasComp(carrier.Comp.Carried))
            _drawDepthSystem.Refresh(carrier.Comp.Carried);
    }

    [SubscribeLocalEvent]
    private void OnKsGetDrawDepth(Entity<KsBeingCarriedComponent> carried, ref KsGetDrawDepthEvent args)
    {
        // Still there while it shuts down, and no longer carried.
        if (carried.Comp.LifeStage > ComponentLifeStage.Running ||
            !_spriteQuery.TryComp(carried.Comp.Carrier, out var carrierSprite))
        {
            return;
        }

        if (_drawDepthSystem.GetScreenDirection(carried.Comp.Carrier) == Direction.North)
            args.RaiseTo(carrierSprite.DrawDepth + 1);
        else
            args.LimitBelow(carrierSprite.DrawDepth - 1);
    }

    public override void FrameUpdate(float frameTime)
    {
        var eyeRotation = _eyeManager.CurrentEye.Rotation;

        var query = AllEntityQuery<KsBeingCarriedComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var carriedComponent, out var spriteComponent, out var transformComponent))
        {
            // Watched from the first frame its carrier is known here, which a carry arriving by state may not be at
            //     startup; the depth is laid then, and again whenever the carrier turns.
            if (Exists(carriedComponent.Carrier) && !_screenFacingQuery.HasComp(carriedComponent.Carrier))
            {
                _drawDepthSystem.EnsureScreenFacing(carriedComponent.Carrier);
                _drawDepthSystem.Refresh(uid);
            }

            _frameOffsetSystem.SetContribution(uid, KsSpriteFrameOffset.Carried,
                ScreenUpOffset(spriteComponent, transformComponent, eyeRotation));
        }
    }

    /// <summary>
    ///     <see cref="ShoulderLiftPixels"/> up the screen, in the sprite's own frame, as <c>KsElevationLiftSystem</c> does it.
    /// </summary>
    private Vector2 ScreenUpOffset(SpriteComponent spriteComponent, TransformComponent transformComponent, Angle eyeRotation)
    {
        var offset = new Vector2(0f, ShoulderLiftPixels / EyeManager.PixelsPerMeter);
        if (spriteComponent.NoRotation)
            return offset;

        // As SpriteSystem.RenderSprite turns the sprite: by its world rotation, less the cardinal it snaps to, then by
        //     the eye.
        var screenRotation = _transformSystem.GetWorldRotation(transformComponent) + eyeRotation;
        if (spriteComponent.SnapCardinals)
            screenRotation -= screenRotation.Reduced().FlipPositive().RoundToCardinalAngle();

        return (-screenRotation).RotateVec(offset);
    }
}
