using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Minigames.Deathmatch;

/// <summary>Draws black over the screen, ramping from clear to opaque across the fade. Removed by <see cref="KsDeathmatchFadeSystem"/>.</summary>
public sealed class KsDeathmatchFadeOverlay(IGameTiming timing, TimeSpan startsAt, TimeSpan duration) : Overlay
{
    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public TimeSpan EndsAt => startsAt + duration;

    private float _alpha;

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        _alpha = KsDeathmatchFadeSystem.Alpha(timing.CurTime, startsAt, duration);
        return _alpha > 0f;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        args.ScreenHandle.DrawRect(new UIBox2(Vector2.Zero, args.ViewportBounds.Size), Color.Black.WithAlpha(_alpha));
    }
}
