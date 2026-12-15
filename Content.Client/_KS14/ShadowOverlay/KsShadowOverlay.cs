using System.Linq;
using System.Numerics;
using Content.Client._KS14.ZLevel;
using Content.Shared._KS14.ZLevel.Physics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Client._KS14.ShadowOverlay;

public sealed partial class KsShadowOverlay : Overlay
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityManager _entityManager = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<KsZLevelTransitSpriteComponent> _transitSpriteQuery = default!;
    [Dependency] private EntityQuery<KsZLevelTransitComponent> _transitQuery = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;
    private const int ConstZIndex = (int)Shared.DrawDepth.DrawDepth.Mobs;
    private const LookupFlags EntityLookupFlags = LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Uncontained | LookupFlags.Approximate;

    /// <summary>
    ///     What a shadow shrinks to, and fades to, when its owner is a full z-level up mid-transit.
    /// </summary>
    private const float MinTransitShadowScale = 0.5f;
    private const float MinTransitShadowAlpha = 0.35f;

    private readonly HashSet<Entity<KsShadowComponent>> _entities = [];
    private List<Entity<MapGridComponent>> _grids = [];

    public KsShadowOverlay()
    {
        ZIndex = ConstZIndex;
    }

    /// <summary>
    ///     A sprite's offset as a shadow follows it, as a vector in the grid's frame. The offset lies in the entity's
    ///         frame, which <c>SpriteSystem.RenderSprite</c> turns by <c>-eyeRotation</c> for a NoRotation sprite and by
    ///         <c>worldRotation - cardinal</c> otherwise (cardinal being the on-screen angle rounded to a quarter turn
    ///         for SnapCardinals sprites, zero for the rest). Sprite rotation is inside the offset, so it plays no part.
    /// </summary>
    public static Vector2 GetSpriteOffset(SpriteComponent spriteComponent, Angle localRotation, Angle localEyeRotation)
    {
        var offset = spriteComponent.Offset;
        if (offset == Vector2.Zero)
            return offset;

        if (spriteComponent.NoRotation)
            return (-localEyeRotation).RotateVec(offset);

        var cardinal = spriteComponent.SnapCardinals
            ? (localRotation + localEyeRotation).Reduced().FlipPositive().RoundToCardinalAngle()
            : Angle.Zero;

        return (localRotation - cardinal).RotateVec(offset);
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (args.Viewport.Eye == null ||
            !_entityManager.EntityQuery<KsShadowComponent>().Any())
            return false;

        return true;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var bounds = args.WorldBounds;

        _grids.Clear();
        // doesnt work off grids, intentional
        _mapSystem.FindGridsIntersecting(args.MapId, bounds, ref _grids, approx: true);
        if (_grids.Count == 0)
            return;

        var worldHandle = args.WorldHandle;
        var transformQuery = _entityManager.TransformQuery;
        var eyeRotation = args.Viewport.Eye?.Rotation ?? Angle.Zero;

        foreach (var grid in _grids)
        {
            var gridInvMatrix = _transformSystem.GetInvWorldMatrix(grid);
            var localBounds = gridInvMatrix.TransformBox(bounds);

            _entities.Clear();
            _entityLookupSystem.GetLocalEntitiesIntersecting(grid.Owner, localBounds, _entities, flags: EntityLookupFlags);

            if (_entities.Count == 0)
                continue;

            var localEyeRotation = eyeRotation - gridInvMatrix.Rotation();
            var gridMatrix = _transformSystem.GetWorldMatrix(grid.Owner);
            worldHandle.SetTransform(gridMatrix);

            foreach (var entity in _entities)
            {
                if (entity.Comp.Sprite is not { } sprite ||
                    !_spriteQuery.TryGetComponent(entity, out var spriteComponent))
                    continue;

                var transformComponent = transformQuery.GetComponent(entity.Owner);
                var texture = _spriteSystem.Frame0(sprite);

                var position = transformComponent.LocalPosition;
                var shadowScale = spriteComponent.Scale;
                var shadowModulate = entity.Comp.Modulate;

                // A transiting entity's sprite is lifted and rescaled to sell the fall, so its shadow must not
                //      inherit any of that: it stays on the floor below, and only shrinks and fades with how far
                //      up its owner still is.
                if (_transitSpriteQuery.TryGetComponent(entity.Owner, out var transitSpriteComponent) &&
                    _transitQuery.TryGetComponent(entity.Owner, out var transitComponent))
                {
                    var grounded = 1f - Math.Clamp(transitComponent.Height, 0f, 1f);

                    shadowScale = transitSpriteComponent.PreLiftScale * (MinTransitShadowScale + (1f - MinTransitShadowScale) * grounded);
                    shadowModulate = shadowModulate.WithAlpha(shadowModulate.A * (MinTransitShadowAlpha + (1f - MinTransitShadowAlpha) * grounded));
                }

                // The sprite's own offset (a mob raised on a table, a drone flying in) moves the shadow with it, unscaled.
                var spriteOffset = GetSpriteOffset(spriteComponent, transformComponent.LocalRotation, localEyeRotation);

                var quad = new Box2Rotated(box: Box2.CenteredAround(position + spriteOffset + entity.Comp.Offset * shadowScale, texture.Size / (float)EyeManager.PixelsPerMeter * shadowScale), -localEyeRotation, position + spriteOffset);

                worldHandle.DrawTextureRectRegion(
                    texture,
                    quad,
                    modulate: shadowModulate
                );
            }
        }

        worldHandle.SetTransform(Matrix3x2.Identity);
    }
}
