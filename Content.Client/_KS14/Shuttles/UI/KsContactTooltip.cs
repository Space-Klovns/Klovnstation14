using System.Numerics;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>The radar's hover tooltip, attributing a contact to the sensors and ships that see it.</summary>
public sealed class KsContactTooltip(Font font, KsContactText text)
{
    private const float TextScale = 0.8f;

    /// <summary>The mouse in control pixels, null while it's elsewhere.</summary>
    public Vector2? MousePosition { get; set; }

    /// <param name="hits">Where each contact was drawn this frame.</param>
    public void Draw(DrawingHandleScreen handle, in KsScopeFrame frame, List<(Vector2 ScreenPos, KsSensorContactState Contact)> hits)
    {
        if (MousePosition is not { } mousePosition)
            return;

        if (NearestContact(hits, mousePosition, 20f * frame.UIScale) is { } contact)
            DrawBox(handle, frame, mousePosition, Lines(frame, contact));
    }

    private static KsSensorContactState? NearestContact(List<(Vector2 ScreenPos, KsSensorContactState Contact)> hits, Vector2 mousePosition, float range)
    {
        KsSensorContactState? nearest = null;

        foreach (var (pos, contact) in hits)
        {
            var distance = (pos - mousePosition).Length();
            if (distance < range)
            {
                range = distance;
                nearest = contact;
            }
        }

        return nearest;
    }

    private List<(string Text, Color Color)> Lines(in KsScopeFrame frame, KsSensorContactState contact)
    {
        var hud = frame.Hud;

        // A bearing contact's position block is zeroed, so the coordinate line would
        // print a (0, 0) lie; show the bearing instead. A hit point only ever exists
        // for a bearing contact with a strobe, so the fallthrough cannot leak.
        var whereLine = contact.Quality == KsPositionQuality.Bearing && contact.Bearing is { } strobe
            ? text.Bearing(strobe)
            : text.PositionAndRange(contact, frame.CurTime);

        var lines = new List<(string Text, Color Color)>
        {
            (text.Name(contact), hud.TooltipText),
            contact.Live ? (text.LiveText, hud.Live) : (text.LastSeen(contact, frame.CurTime), hud.Memory),
            (whereLine, hud.TooltipDetail),
        };

        foreach (var source in contact.Sources)
            lines.Add((text.SourceLine(source), hud.TooltipDetail));

        return lines;
    }

    private void DrawBox(DrawingHandleScreen handle, in KsScopeFrame frame, Vector2 mousePosition, List<(string Text, Color Color)> lines)
    {
        var width = 0f;
        var height = 6f;
        var dims = new List<Vector2>(lines.Count);

        foreach (var (lineText, _) in lines)
        {
            var dimensions = handle.GetDimensions(font, lineText, TextScale);
            dims.Add(dimensions);
            width = Math.Max(width, dimensions.X);
            height += dimensions.Y + 2f;
        }

        width += 12f;

        var size = new Vector2(width, height);
        var origin = frame.KeepInView(mousePosition + new Vector2(16f, 8f), size);

        var box = new UIBox2(origin, origin + size);
        handle.DrawRect(box, frame.Hud.TooltipBackground);
        handle.DrawRect(box, frame.Hud.TooltipBorder, false);

        var linePos = origin + new Vector2(6f, 4f);
        for (var i = 0; i < lines.Count; i++)
        {
            handle.DrawString(font, linePos, lines[i].Text, TextScale, lines[i].Color);
            linePos += new Vector2(0f, dims[i].Y + 2f);
        }
    }
}
