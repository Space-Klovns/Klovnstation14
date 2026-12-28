using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Timing;

namespace Content.Client._KS14.PopupLocalization;

/// <summary>
///     Draws the rainbow popups, big and near the top of the window, each letter a hue further round the wheel. A control
///         over the whole window, so it stays readable over a full-window fade, which a viewport overlay would be under.
/// </summary>
public sealed class KsRainbowPopupControl : Control
{
    /// <summary>How long the fade-out at the end of a popup takes.</summary>
    private static readonly TimeSpan FadeOut = TimeSpan.FromSeconds(0.6);

    /// <summary>How long one trip through the hues takes, and how far along it each next letter is.</summary>
    private const float HueSeconds = 1.5f;
    private const float HueStep = 0.08f;

    private readonly IGameTiming _timing;
    private readonly Font _font;
    private readonly List<(string Text, TimeSpan StartsAt, TimeSpan Lifetime)> _popups = new();

    public KsRainbowPopupControl(IGameTiming timing, Font font)
    {
        _timing = timing;
        _font = font;

        // Decorative: whatever is under it keeps its clicks.
        MouseFilter = MouseFilterMode.Ignore;
    }

    /// <summary>Every popup is over, so the control has no more use.</summary>
    public bool Finished => _popups.TrueForAll(popup => _timing.CurTime > popup.StartsAt + popup.Lifetime);

    /// <summary>How many popups are held, over or not.</summary>
    public int Count => _popups.Count;

    public void Add(string text, TimeSpan startsAt, TimeSpan lifetime)
    {
        Prune();
        _popups.Add((text, startsAt, lifetime));
    }

    private void Prune()
    {
        var now = _timing.CurTime;
        _popups.RemoveAll(popup => now > popup.StartsAt + popup.Lifetime);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var row = 0;
        foreach (var (text, startsAt, lifetime) in _popups)
        {
            var elapsed = _timing.CurTime - startsAt;
            if (elapsed < TimeSpan.Zero || elapsed > lifetime)
                continue;

            var alpha = (float) Math.Clamp((lifetime - elapsed) / FadeOut, 0d, 1d);
            var pop = 1f + 0.4f * MathF.Max(0f, 1f - (float) elapsed.TotalSeconds * 4f);
            DrawRainbow(handle, text, (float) elapsed.TotalSeconds, alpha, pop * UIScale, row++);
        }
    }

    private void DrawRainbow(DrawingHandleScreen handle, string text, float seconds, float alpha, float scale, int row)
    {
        // Rows step by the unscaled line height, so a popup in its size pop does not overlap the row below.
        var total = handle.GetDimensions(_font, text, scale);
        var lineHeight = _font.GetLineHeight(UIScale);
        var position = new Vector2(PixelWidth / 2f - total.X / 2f, PixelHeight * 0.25f - total.Y / 2f + row * lineHeight);
        var index = 0;
        foreach (var rune in text.EnumerateRunes()) // not chars, which are only halves of an emoji
        {
            var letter = rune.ToString();
            var hue = (seconds / HueSeconds - index++ * HueStep) % 1f;
            if (hue < 0f)
                hue += 1f;

            handle.DrawString(_font, position, letter, scale, Color.FromHsv(new Vector4(hue, 0.85f, 1f, alpha)));
            position.X += handle.GetDimensions(_font, letter, scale).X;
        }
    }
}
