using System.Numerics;
using Content.Client._KS14.Weapons.Ranged.AimRecoil;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Weapons.Ranged.AmmoHud;

/// <summary>
///     Draws the rounds left beside the crosshair (<see cref="KsAmmoHudSystem"/>): up and to the right of it, clear of the
///         held gun's icon below.
/// </summary>
public sealed partial class KsAmmoHudOverlay : Overlay
{
    private const int CountFontSize = 25;
    private const int CapacityFontSize = 17;

    /// <summary>
    ///     Between the crosshair's edge and the text, in pixels at a scale of 1.
    /// </summary>
    private const float Margin = 1f;

    /// <summary>
    ///     The share of a full magazine at which the count turns to <see cref="LowColor"/>.
    /// </summary>
    private const float LowShare = 0.25f;

    /// <summary>
    ///     How long an empty gun's count is lit, and then dimmed.
    /// </summary>
    private const double BlinkSeconds = 0.25;

    private static readonly Color LowColor = Color.FromHex("#FFB52E");
    private static readonly Color EmptyColor = Color.FromHex("#FF3B30");
    private static readonly TextOutline Outline = new(1f, Color.Black.WithAlpha(0.6f));

    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IResourceCache _resourceCache = default!;
    [Dependency] private KsAimCrosshairSystem _aimCrosshairSystem = default!;
    [Dependency] private KsAmmoHudSystem _ammoHudSystem = default!;

    private Font? _countFont;
    private Font? _capacityFont;
    private KsAimCrosshairSystem.Sight _sight;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _ammoHudSystem.Ammo != null &&
               args.ViewportControl is { } viewport &&
               _aimCrosshairSystem.TryGetSight(viewport, args.MapId, out _sight);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_ammoHudSystem.Ammo is not var (count, capacity))
            return;

        if (_countFont == null || _capacityFont == null)
        {
            var fontResource = _resourceCache.GetResource<FontResource>("/Fonts/_KS14/VT323/VT323-Regular.ttf");
            _countFont = new VectorFont(fontResource, CountFontSize);
            _capacityFont = new VectorFont(fontResource, CapacityFontSize);
        }

        var handle = args.ScreenHandle;
        var scale = _sight.Scale;
        var color = _ammoHudSystem.Color;
        var countColor = color;
        if (count == 0)
        {
            var lit = _configurationManager.GetCVar(CCVars.ReducedMotion) || _gameTiming.RealTime.TotalSeconds % (BlinkSeconds * 2) < BlinkSeconds;
            countColor = EmptyColor.WithAlpha(lit ? 1f : 0.35f);
        }
        else if ((float)count <= (float)capacity * LowShare)
        {
            countColor = LowColor;
        }

        // No magazine in it at all.
        var countText = capacity == 0 && count == 0 ? "--" : count.ToString();
        var bottom = _sight.Position.Y;
        var left = _sight.Position.X + _sight.Radius + Margin * scale;

        var width = handle.DrawString(_countFont, new Vector2(left, bottom - _countFont.GetLineHeight(scale)), countText, scale, countColor, Outline).X;
        if (capacity == 0)
            return;

        // On the same baseline as the count.
        var top = bottom - _countFont.GetLineHeight(scale) + _countFont.GetAscent(scale) - _capacityFont.GetAscent(scale);
        handle.DrawString(_capacityFont, new Vector2(left + width, top), $"/{capacity}", scale, color.WithAlpha(0.65f), Outline);
    }
}
