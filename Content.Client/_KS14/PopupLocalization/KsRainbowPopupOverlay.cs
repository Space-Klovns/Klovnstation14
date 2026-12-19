using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._KS14.PopupLocalization;

/// <summary>Draws the rainbow popups, big and near the top of the screen, each letter a hue further round the wheel.</summary>
public sealed class KsRainbowPopupOverlay(IGameTiming timing, Font font) : Overlay
{
    /// <summary>How long the fade-out at the end of a popup takes.</summary>
    private static readonly TimeSpan FadeOut = TimeSpan.FromSeconds(0.6);

    /// <summary>How long one trip through the hues takes, and how far along it each next letter is.</summary>
    private const float HueSeconds = 1.5f;
    private const float HueStep = 0.08f;

    private readonly List<(string Text, TimeSpan StartsAt, TimeSpan Lifetime)> _popups = new();

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    /// <summary>Every popup is over, so the overlay has no more use.</summary>
    public bool Finished => _popups.TrueForAll(popup => timing.CurTime > popup.StartsAt + popup.Lifetime);

    public void Add(string text, TimeSpan startsAt, TimeSpan lifetime)
    {
        Prune();
        _popups.Add((text, startsAt, lifetime));
    }

    /// <summary>How many popups are held, over or not.</summary>
    public int Count => _popups.Count;

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        Prune();
        return _popups.Count > 0;
    }

    private void Prune()
    {
        var now = timing.CurTime;
        _popups.RemoveAll(popup => now > popup.StartsAt + popup.Lifetime);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var row = 0;
        foreach (var (text, startsAt, lifetime) in _popups)
        {
            var elapsed = timing.CurTime - startsAt;
            if (elapsed < TimeSpan.Zero || elapsed > lifetime)
                continue;

            var alpha = (float) Math.Clamp((lifetime - elapsed) / FadeOut, 0d, 1d);
            var pop = 1f + 0.4f * MathF.Max(0f, 1f - (float) elapsed.TotalSeconds * 4f);
            DrawRainbow(args.ScreenHandle, text, args.ViewportBounds, (float) elapsed.TotalSeconds, alpha, pop, row++);
        }
    }

    private void DrawRainbow(DrawingHandleScreen handle, string text, UIBox2i bounds, float seconds, float alpha, float scale, int row)
    {
        // Rows step by the unscaled line height, so a popup in its size pop does not overlap the row below.
        var total = handle.GetDimensions(font, text, scale);
        var lineHeight = font.GetLineHeight(1f);
        var position = new Vector2(bounds.Width / 2f - total.X / 2f, bounds.Height * 0.25f - total.Y / 2f + row * lineHeight);
        for (var index = 0; index < text.Length; index++)
        {
            var letter = text[index].ToString();
            var hue = (seconds / HueSeconds - index * HueStep) % 1f;
            if (hue < 0f)
                hue += 1f;

            handle.DrawString(font, position, letter, scale, Color.FromHsv(new Vector4(hue, 0.85f, 1f, alpha)));
            position.X += handle.GetDimensions(font, letter, scale).X;
        }
    }
}
