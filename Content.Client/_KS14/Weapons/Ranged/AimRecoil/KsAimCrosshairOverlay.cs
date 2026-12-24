using System.Numerics;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Weapons.Ranged.AimRecoil;

/// <summary>
///     Draws the crosshair of <see cref="KsAimCrosshairSystem"/> where the gun is really aimed, with its arms as far apart
///         as the next round can land at that distance.
/// </summary>
public sealed partial class KsAimCrosshairOverlay : Overlay
{
    private static readonly SpriteSpecifier.Rsi OpenBoltSight =
        new(new ResPath("/Textures/Interface/Misc/crosshair_pointers.rsi"), "gun_bolt_sight");

    private static readonly Color MainColor = Color.White.WithAlpha(0.9f);
    private static readonly Color OutlineColor = Color.Black.WithAlpha(0.7f);

    // In pixels at a UI scale of 1.
    private const float ArmLength = 8f;
    private const float ArmWidth = 2f;
    private const float MinGap = 4f;
    private const float MaxGap = 90f;

    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private KsAimCrosshairSystem _aimCrosshairSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private EntityQuery<ChamberMagazineAmmoProviderComponent> _chamberMagazineQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _transformQuery = default!;

    private Vector2 _position;
    private float _gap;
    private float _scale;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (_aimCrosshairSystem.Viewport is not { } viewport ||
            args.ViewportControl != viewport ||
            !_transformQuery.HasComp(_aimCrosshairSystem.AimerUid))
            return false;

        var mouse = _inputManager.MouseScreenPosition;
        var mouseMap = _eyeManager.PixelToMap(mouse);
        var aimerMap = _transformSystem.GetMapCoordinates(_aimCrosshairSystem.AimerUid);
        if (mouseMap.MapId == MapId.Nullspace || mouseMap.MapId != aimerMap.MapId)
            return false;

        // Only the push is taken through the world and back: with none, the crosshair is on the mouse to the pixel.
        var toMouse = mouseMap.Position - aimerMap.Position;
        var pushedPosition = aimerMap.Position + _aimCrosshairSystem.Offset.RotateVec(toMouse);
        _position = mouse.Position + viewport.WorldToScreen(pushedPosition) - viewport.WorldToScreen(mouseMap.Position);

        _scale = Math.Clamp((viewport as Control)?.UIScale ?? 1f, 1f, 2f);

        // A round lands within half the spread either way.
        var halfSpread = Math.Min(_aimCrosshairSystem.Spread.Theta * 0.5, MathHelper.PiOver4);
        var reach = (viewport.WorldToScreen(mouseMap.Position) - viewport.WorldToScreen(aimerMap.Position)).Length();
        _gap = Math.Clamp(reach * (float)Math.Tan(halfSpread), MinGap * _scale, MaxGap * _scale);

        return float.IsFinite(_position.X) && float.IsFinite(_position.Y) && float.IsFinite(_gap);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.ScreenHandle;

        // As the ordinary crosshair says it: the gun can't fire until its bolt is closed.
        if (_chamberMagazineQuery.TryComp(_aimCrosshairSystem.GunUid, out var chamberMagazineComponent) && chamberMagazineComponent.BoltClosed == false)
        {
            var sight = _spriteSystem.Frame0(OpenBoltSight);
            var size = (Vector2)sight.Size * 0.6f * _scale;
            handle.DrawTextureRect(sight, UIBox2.FromDimensions(_position - size * 0.5f, size), MainColor);
            return;
        }

        // The outline first, all of it, so no arm's covers another.
        DrawCross(handle, 1f, OutlineColor);
        DrawCross(handle, 0f, MainColor);
    }

    private void DrawCross(DrawingHandleScreen handle, float grow, Color color)
    {
        var halfWidth = ArmWidth * _scale * 0.5f + grow;
        var start = _gap - grow;
        var end = _gap + ArmLength * _scale + grow;

        handle.DrawRect(new UIBox2(_position.X - halfWidth, _position.Y - halfWidth, _position.X + halfWidth, _position.Y + halfWidth), color);
        handle.DrawRect(new UIBox2(_position.X + start, _position.Y - halfWidth, _position.X + end, _position.Y + halfWidth), color);
        handle.DrawRect(new UIBox2(_position.X - end, _position.Y - halfWidth, _position.X - start, _position.Y + halfWidth), color);
        handle.DrawRect(new UIBox2(_position.X - halfWidth, _position.Y + start, _position.X + halfWidth, _position.Y + end), color);
        handle.DrawRect(new UIBox2(_position.X - halfWidth, _position.Y - end, _position.X + halfWidth, _position.Y - start), color);
    }
}
