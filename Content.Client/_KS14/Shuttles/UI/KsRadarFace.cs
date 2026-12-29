using System.Numerics;
using Content.Shared._KS14.Sensors.Prototypes;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>
///     The radar's instrument face, drawn whether or not there is a picture to show on it: background, range rings,
///         spokes, compass rim and the "JAMMED" alarm.
/// </summary>
public sealed class KsRadarFace(Font font)
{
    private readonly string _jammedText = Loc.GetString("ks-sensor-jammed");

    /// <summary>
    ///     Themes the instrument face only (background, range rings, ring labels).
    ///         Contact and cone colours stay per-sensor-tier from the HUD prototype.
    /// </summary>
    public KsInstrumentPalette Palette { get; set; } = new();

    /// <summary>
    ///     The instrument face under the whole picture: palette background, labelled
    ///         range rings at even fractions of the display range, faint radial spokes
    ///         and the ticked compass rim on the outermost ring. Replaces the vanilla
    ///         near-invisible DrawBacking/DrawCircles pair.
    /// </summary>
    /// <param name="range">The display range in metres: the outermost ring's radius.</param>
    /// <param name="ringCount">How many range rings there are, the compass rim included.</param>
    public void Draw(DrawingHandleScreen handle, Vector2 size, Vector2 centre, float range, float pixelsPerMetre, int ringCount, float uiScale)
    {
        handle.DrawRect(new UIBox2(Vector2.Zero, size), Palette.Background);

        if (range <= 0f)
            return;

        // Faint radial spokes every 45 degrees, under the rings.
        for (var deg = 0; deg < 360; deg += 45)
        {
            var dir = new Vector2(MathF.Sin(MathHelper.DegreesToRadians(deg)), -MathF.Cos(MathHelper.DegreesToRadians(deg)));
            handle.DrawLine(centre, centre + dir * (range * pixelsPerMetre), Palette.AccentDim.WithAlpha(0.2f));
        }

        var count = Math.Max(1, ringCount);
        for (var i = 1; i <= count; i++)
        {
            var ringRange = range * i / count;
            var radius = ringRange * pixelsPerMetre;

            // The outermost ring is the compass rim and gets the tick pass; the
            // inner rings stay quiet so the picture reads over them.
            if (i == count)
                KsInstrumentDraw.DrawRingTicks(handle, centre, radius, uiScale, Palette.AccentDim.WithAlpha(0.55f), Palette.AccentDim, Palette.Accent);
            else
                handle.DrawCircle(centre, radius, Palette.AccentDim.WithAlpha(0.3f), false);

            KsInstrumentDraw.DrawRingLabel(handle, font, centre, radius, ringRange, size, uiScale, Palette.TextDim);
        }
    }

    /// <summary>The "JAMMED" alarm text, top-centre, pulsing red. Reduce-motion holds it steady at full strength.</summary>
    public void DrawJammed(DrawingHandleScreen handle, KsSensorHudPrototype hud, float width, float uiScale, TimeSpan curTime, bool reducedMotion)
    {
        var scale = hud.JammedTextScale;
        var dimensions = handle.GetDimensions(font, _jammedText, scale);
        var pos = new Vector2((width - dimensions.X) / 2f, 6f * uiScale);
        var pulse = hud.JammedPulse.Eval(curTime.TotalSeconds, reducedMotion);

        handle.DrawString(font, pos, _jammedText, scale, hud.JammedColor.WithAlpha(Math.Clamp(pulse, 0f, 1f)));
    }
}
