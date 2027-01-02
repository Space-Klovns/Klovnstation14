using System.Numerics;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>
///     Draws the text beside a contact on the radar: the full readout on the scope, and the compact label of one pinned
///         to the rim. The words come from <see cref="KsContactText"/>.
/// </summary>
public sealed class KsContactLabels(Font font, KsContactText text, IPrototypeManager prototypeManager)
{
    private const float NameScale = 0.7f;
    private const float DetailScale = 0.6f;

    /// <summary>
    ///     How much of the per-contact text readout (name, coords, range, intel) to
    ///         draw. Which lines survive a cutback is prototype data, not code: see
    ///         <see cref="KsSensorIntelPrototype.Detail"/> and the HUD prototype's
    ///         name/position/age levels.
    /// </summary>
    public KsContactDetail Detail { get; set; } = KsContactDetail.Full;

    /// <summary>
    ///     Draws a contact's text readout as a left-aligned stack starting at
    ///         its upper-right corner: name, coordinates + range, memory age and the readout roster.
    /// </summary>
    /// <param name="besideHull">For a contact drawn as its full hull, whatever its render mode: the text keeps clear of the silhouette.</param>
    public void DrawReadout(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Vector2 estimatedPosition, Color color, bool besideHull)
    {
        if (Detail == KsContactDetail.None)
            return;

        var hud = frame.Hud;
        var line = ReadoutAnchor(frame, contact, estimatedPosition, besideHull || contact.RenderMode == KsContactRenderMode.Outline);

        if (Detail >= hud.NameDetail)
        {
            handle.DrawString(font, line, text.Name(contact), NameScale, color);
            line += new Vector2(0f, 11f);
        }

        if (Detail >= hud.PositionDetail)
        {
            handle.DrawString(font, line, text.PositionAndRange(contact, frame.CurTime), DetailScale, color.WithAlpha(hud.ReadoutDetailAlpha));
            line += new Vector2(0f, 10f);
        }

        if (!contact.Live && Detail >= hud.AgeDetail)
        {
            handle.DrawString(font, line, text.LastSeen(contact, frame.CurTime), DetailScale, color.WithAlpha(hud.ReadoutDetailAlpha));
            line += new Vector2(0f, 10f);
        }

        DrawRoster(handle, hud, contact, line, color);
    }

    /// <summary>The detail level can change between state pushes, so it is applied here rather than when the lines are composed.</summary>
    private void DrawRoster(DrawingHandleScreen handle, KsSensorHudPrototype hud, KsSensorContactState contact, Vector2 line, Color color)
    {
        if (text.RosterLines(contact) is not { } roster)
            return;

        foreach (var (detail, hasValue, lineText) in roster)
        {
            if (Detail < detail)
                continue;

            var alpha = hasValue ? hud.ReadoutDetailAlpha : hud.ReadoutUnresolvedAlpha;
            handle.DrawString(font, line, lineText, DetailScale, color.WithAlpha(alpha));
            line += new Vector2(0f, 10f);
        }
    }

    /// <summary>
    ///     Anchors a contact's readout just outside the upper-right of its silhouette
    ///         (max screen X, min screen Y of the four projected corners), so the
    ///         left-aligned text sits beside the outline rather than over the centre of
    ///         mass at any rotation. Blip-rendered contacts have no outline, so their
    ///         anchor sits just off the marker.
    /// </summary>
    private static Vector2 ReadoutAnchor(in KsScopeFrame frame, KsSensorContactState contact, Vector2 estimatedPosition, bool hasSilhouette)
    {
        if (!hasSilhouette)
            return frame.ToView(estimatedPosition) + new Vector2(6f, -6f);

        var (bottomLeft, bottomRight, topRight, topLeft) = frame.SilhouetteCorners(contact, estimatedPosition);
        var right = MathF.Max(MathF.Max(bottomLeft.X, bottomRight.X), MathF.Max(topRight.X, topLeft.X));
        var top = MathF.Min(MathF.Min(bottomLeft.Y, bottomRight.Y), MathF.Min(topRight.Y, topLeft.Y));

        return new Vector2(right + 4f, top);
    }

    /// <summary>
    ///     The compact readout for a rim-pinned contact: name and coordinates only, kept
    ///         fully on screen. Intel, memory-age and source lines are reserved for
    ///         contacts inside the box so the edge stays uncluttered.
    /// </summary>
    public void DrawRimLabel(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Vector2 rimPos, Color color)
    {
        if (Detail == KsContactDetail.None)
            return;

        var hud = frame.Hud;
        var showName = Detail >= hud.NameDetail;
        var showCoords = Detail >= hud.PositionDetail;

        if (!showName && !showCoords)
            return;

        var name = showName ? text.Name(contact) : string.Empty;
        var coords = showCoords ? text.PositionAndRange(contact, frame.CurTime) : string.Empty;

        var nameDim = showName ? handle.GetDimensions(font, name, NameScale) : Vector2.Zero;
        var coordsDim = showCoords ? handle.GetDimensions(font, coords, DetailScale) : Vector2.Zero;

        var top = RimStackTop(frame, rimPos, new Vector2(MathF.Max(nameDim.X, coordsDim.X), nameDim.Y + coordsDim.Y));

        if (showName)
            handle.DrawString(font, top, name, NameScale, color);

        if (showCoords)
            handle.DrawString(font, top + new Vector2(0f, nameDim.Y), coords, DetailScale, color.WithAlpha(hud.ReadoutDetailAlpha));
    }

    /// <summary>
    ///     The bearing contact's rim label: name, bearing line, and any resolved intel
    ///         readouts. The full label roster is reserved for positioned contacts; at
    ///         the rim only actual values earn a line.
    /// </summary>
    public void DrawBearingRimLabel(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, KsBearingLine strobe, Vector2 rimPos, Color color)
    {
        if (Detail == KsContactDetail.None)
            return;

        var lines = BearingLines(frame.Hud, contact, strobe);
        if (lines.Count == 0)
            return;

        var block = Vector2.Zero;
        var dims = new List<Vector2>(lines.Count);

        foreach (var (lineText, scale, _) in lines)
        {
            var dimensions = handle.GetDimensions(font, lineText, scale);
            dims.Add(dimensions);
            block = new Vector2(MathF.Max(block.X, dimensions.X), block.Y + dimensions.Y);
        }

        var linePos = RimStackTop(frame, rimPos, block);
        for (var i = 0; i < lines.Count; i++)
        {
            handle.DrawString(font, linePos, lines[i].Text, lines[i].Scale, color.WithAlpha(lines[i].Alpha));
            linePos += new Vector2(0f, dims[i].Y);
        }
    }

    private List<(string Text, float Scale, float Alpha)> BearingLines(KsSensorHudPrototype hud, KsSensorContactState contact, KsBearingLine strobe)
    {
        var lines = new List<(string Text, float Scale, float Alpha)>();

        if (Detail >= hud.NameDetail)
            lines.Add((text.Name(contact), NameScale, 1f));

        // The bearing IS this contact's position line, so it answers to the same level.
        if (Detail >= hud.PositionDetail)
            lines.Add((text.Bearing(strobe), DetailScale, hud.ReadoutDetailAlpha));

        foreach (var (intelId, value) in contact.Intel)
        {
            if (prototypeManager.TryIndex(intelId, out var proto) && Detail >= proto.Detail)
                lines.Add(($"{Loc.GetString(proto.Label)}: {text.Readout(value)}", DetailScale, hud.ReadoutDetailAlpha));
        }

        return lines;
    }

    /// <summary>Centres a stack of text on its rim point, then keeps it inside the view so it never spills off screen.</summary>
    private static Vector2 RimStackTop(in KsScopeFrame frame, Vector2 rimPos, Vector2 block)
    {
        return frame.KeepInView(rimPos - new Vector2(block.X / 2f, 0f), block);
    }
}
