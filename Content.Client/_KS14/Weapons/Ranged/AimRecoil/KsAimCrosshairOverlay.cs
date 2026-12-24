using System.Numerics;
using Content.Client.CombatMode;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Weapons.Ranged.AimRecoil;

/// <summary>
///     Draws the ordinary combat mode crosshair (<see cref="CombatModeIndicatorsOverlay"/>) where the gun is really aimed
///         (<see cref="KsAimCrosshairSystem"/>) rather than at the mouse. It looks the same but for a dot in its middle, as
///         there is no cursor there to aim with, and grows once the gun's spread at that distance is wider than it.
///     An overlay of its own, so that it is there for a player who has turned the ordinary one off: they would have no
///         way to tell where they are aiming.
/// </summary>
public sealed partial class KsAimCrosshairOverlay : Overlay
{
    private static readonly ResPath SightsPath = new("/Textures/_KS14/Interface/Misc/crosshair_pointers.rsi");
    private static readonly SpriteSpecifier.Rsi GunSight = new(SightsPath, "gun_sight");
    private static readonly SpriteSpecifier.Rsi GunBoltSight = new(SightsPath, "gun_bolt_sight");

    // CombatModeIndicatorsOverlay's own.
    private static readonly Color MainColor = Color.White.WithAlpha(0.3f);
    private static readonly Color StrokeColor = Color.Black.WithAlpha(0.5f);

    private static readonly Color DotColor = Color.White.WithAlpha(0.9f);

    [Dependency] private KsAimCrosshairSystem _aimCrosshairSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private EntityQuery<ChamberMagazineAmmoProviderComponent> _chamberMagazineQuery = default!;

    private readonly KsGunSightRenderer _gunSightRenderer = new();
    private KsAimCrosshairSystem.Sight _sight;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _aimCrosshairSystem.Viewport is { } viewport &&
               args.ViewportControl == viewport &&
               _aimCrosshairSystem.TryGetSight(viewport, args.MapId, out _sight);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.ScreenHandle;

        // As the ordinary crosshair says it: the gun can't fire until its bolt is closed.
        var boltOpen = _chamberMagazineQuery.TryComp(_aimCrosshairSystem.GunUid, out var chamberMagazineComponent) &&
                       chamberMagazineComponent.BoltClosed == false;

        var texture = _spriteSystem.Frame0(boltOpen ? GunBoltSight : GunSight);
        _gunSightRenderer.Draw(handle, texture, _sight.Position, _sight.StrokeSize, StrokeColor);
        _gunSightRenderer.Draw(handle, texture, _sight.Position, _sight.MainSize, MainColor);

        if (boltOpen)
            return;

        DrawDot(handle, 2f * _sight.Scale, StrokeColor);
        DrawDot(handle, 1f * _sight.Scale, DotColor);
    }

    private void DrawDot(DrawingHandleScreen handle, float halfSize, Color color)
    {
        var halfExtents = new Vector2(halfSize, halfSize);
        handle.DrawRect(new UIBox2(_sight.Position - halfExtents, _sight.Position + halfExtents), color);
    }
}
