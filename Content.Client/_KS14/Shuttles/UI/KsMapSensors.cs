using System.Numerics;
using Content.Shared._KS14.Sensors;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>The sector map's sensor picture: the datalink network's coverage cones, and its live contacts.</summary>
public sealed class KsMapSensors(Font font)
{
    /// <summary>How far inside the chart edge an off-view ally's pin sits, leaving room for its chevron.</summary>
    private const float EdgePinMargin = 12f;

    /// <summary>Per-frame scratch for the cone vertices.</summary>
    private Vector2[] _coneVerts = Array.Empty<Vector2>();

    /// <summary>Whether the network holds a self-reporting member other than this ship.</summary>
    public static bool HasAlly(List<KsSensorContactState>? contacts)
    {
        if (contacts == null)
            return false;

        foreach (var contact in contacts)
        {
            if (contact.IsAlly())
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The network's coverage cones, own and datalink-relayed alike: every apex
    ///         arrives framed against the console's grid, so one matrix chain places
    ///         them all (fan boundaries ride their apex as world-oriented offsets, see
    ///         <see cref="KsSensorRegionState.WorldOffsets"/>). The radar tab
    ///         deliberately does not draw the relayed ones.
    /// </summary>
    public void DrawCones(DrawingHandleScreen handle, in KsScopeFrame frame, List<KsSensorRegionState>? regions, Matrix3x2 gridToView)
    {
        if (regions == null)
            return;

        foreach (var region in regions)
        {
            if (region.Points.Count < 3)
                continue;

            KsRegionDraw.Draw(handle, frame, region, gridToView, filled: true, ref _coneVerts);
        }
    }

    /// <summary>
    ///     Live position-fixed contacts as tier-coloured markers. Live fixes only: a
    ///         bearing-only track has no charted position, and memory ghosts belong to
    ///         the RADAR/ESM instruments.
    /// </summary>
    /// <param name="centre">The middle of the chart, which off-view allies are pinned relative to.</param>
    /// <param name="viewBounds">What counts as on the chart.</param>
    public void DrawContacts(DrawingHandleScreen handle, in KsScopeFrame frame, List<KsSensorContactState>? contacts, Vector2 centre, UIBox2i viewBounds, bool alliesOnly)
    {
        if (contacts == null)
            return;

        foreach (var contact in contacts)
        {
            if (!contact.Live || contact.Quality != KsPositionQuality.Exact)
                continue;

            var ally = contact.IsAlly();
            if (alliesOnly && !ally)
                continue;

            var color = ally ? frame.Hud.Ally : frame.Hud.GetContactColor(contact.Type);

            // Dead-reckoned like the radar scope, so a moving marker glides between
            // sensor pushes instead of stepping.
            var pos = frame.ToView(contact.EstimatedPosition(frame.CurTime));

            if (viewBounds.Contains(pos.Floored()))
                DrawMarker(handle, frame, contact, pos, color, pinned: false);
            else if (ally)
                DrawPinned(handle, frame, contact, pos, centre, color);
        }
    }

    /// <summary>
    ///     An off-view datalinked ally pins to the chart
    ///         edge with an outward chevron so the operator always knows where the
    ///         network is; every other off-view contact simply drops.
    /// </summary>
    private void DrawPinned(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Vector2 pos, Vector2 centre, Color color)
    {
        // The pin rides the ray from the view centre, so it sits on the true
        // direction from wherever the operator has dragged the chart to.
        var away = pos - centre;
        if (away.LengthSquared() < 1e-6f)
            return;

        var pin = ClampToChartEdge(pos, centre, frame.PixelSize, EdgePinMargin * frame.UIScale);
        DrawEdgeChevron(handle, pin, Vector2.Normalize(away), frame.UIScale, color);
        DrawMarker(handle, frame, contact, pin, color, pinned: true);
    }

    private void DrawMarker(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Vector2 pos, Color color, bool pinned)
    {
        handle.DrawCircle(pos, 4f, color.WithAlpha(0.25f));
        handle.DrawCircle(pos, 4f, color, false);

        if ((contact.Designation ?? contact.Name) is not { } label)
            return;

        // A pinned label would run off the very edge its marker hugs, so it
        // clamps back inside the chart like the range-ring labels do.
        var labelPos = pos + new Vector2(6f, -6f);
        if (pinned)
            labelPos = frame.KeepInView(labelPos, handle.GetDimensions(font, label, 0.8f));

        handle.DrawString(font, labelPos, label, 0.8f, color);
    }

    /// <summary>
    ///     Where the segment from <paramref name="centre"/> toward <paramref name="pos"/> crosses
    ///         the chart rect inset by <paramref name="margin"/>: the standard slab
    ///         test, anchored at the centre so the pin holds its true bearing through
    ///         chart drags and zooms.
    /// </summary>
    private static Vector2 ClampToChartEdge(Vector2 pos, Vector2 centre, Vector2 size, float margin)
    {
        var delta = pos - centre;
        var t = 1f;

        for (var axis = 0; axis < 2; axis++)
        {
            var o = axis == 0 ? centre.X : centre.Y;
            var d = axis == 0 ? delta.X : delta.Y;
            var max = (axis == 0 ? size.X : size.Y) - margin;

            if (MathF.Abs(d) < 1e-6f)
                continue;

            var bound = d > 0f ? max : margin;
            t = MathF.Min(t, (bound - o) / d);
        }

        return centre + delta * MathF.Max(0f, t);
    }

    /// <summary>Two short strokes at a pinned marker, pointing off-chart along the contact's true direction.</summary>
    private static void DrawEdgeChevron(DrawingHandleScreen handle, Vector2 pos, Vector2 outward, float uiScale, Color color)
    {
        var perp = new Vector2(-outward.Y, outward.X);
        var tip = pos + outward * 9f * uiScale;
        var arm = 5f * uiScale;

        handle.DrawLine(tip, tip - outward * arm + perp * arm, color);
        handle.DrawLine(tip, tip - outward * arm - perp * arm, color);
    }
}
