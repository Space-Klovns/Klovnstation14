using Content.Client._KS14.Portal;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.Client._KS14.Planet;

/// <summary>
///     Draws, on this side of a wrapping planet's edge, the part of a sprite across the edge that hangs over it: the view
///         past the edge stops at the edge, so someone walking in from across it would otherwise look cut off by it.
/// </summary>
/// <remarks>
///     Drawn with the mobs, so it goes over the ground and under whatever is drawn above mobs on this side.
/// </remarks>
public sealed partial class KsPlanetWrapSpriteOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    [Dependency] private IEntityManager _entityManager = default!;

    private KsPlanetWrapCopySystem? _copies;
    private SpriteSystem? _sprites;
    private SharedTransformSystem? _transform;

    public KsPlanetWrapSpriteOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = (int) Shared.DrawDepth.DrawDepth.Mobs;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        _copies ??= _entityManager.System<KsPlanetWrapCopySystem>();

        if (KsPortalRenderSystem.PassActive || args.Viewport.Eye is not { } eye)
            return false;

        _copies.GatherOverhanging(eye);
        return _copies.Overhanging.Count > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        _sprites ??= _entityManager.System<SpriteSystem>();
        _transform ??= _entityManager.System<SharedTransformSystem>();
        var eyeRotation = args.Viewport.Eye?.Rotation ?? Angle.Zero;

        foreach (var (uid, shift) in _copies!.Overhanging)
        {
            if (!_entityManager.TryGetComponent<SpriteComponent>(uid, out var sprite) ||
                !_entityManager.TryGetComponent<TransformComponent>(uid, out var xform) ||
                xform.MapID != args.MapId)
            {
                continue;
            }

            var (position, rotation) = _transform.GetWorldPositionRotation(xform);
            _sprites.RenderSprite((uid, sprite), args.WorldHandle, eyeRotation, rotation, position + shift);
        }

        args.WorldHandle.SetTransform(System.Numerics.Matrix3x2.Identity);
    }
}
