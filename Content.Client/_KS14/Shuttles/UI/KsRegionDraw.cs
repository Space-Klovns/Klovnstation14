using System.Numerics;
using Content.Shared._KS14.Sensors;
using Robust.Client.Graphics;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>
///     Draws a coverage region, for the radar and the map alike. Its screen-space vertices are: the apex through the
///         grid matrix (it rides the ship), and the boundary either as world-oriented
///         offsets from the apex (a sensor fan, see
///         <see cref="KsSensorRegionState.WorldOffsets"/>) or through the same grid
///         matrix (a jammer wedge, which follows its mount). TransformNormal applies
///         only the linear part of <paramref name="worldToView"/>, exactly what a
///         translation-free offset needs.
/// </summary>
public static class KsRegionDraw
{
    /// <summary>
    ///     Draws one region in its sensor type's contact colour, so a cone reads as that sensor's reach. An emitting
    ///         cone (radar / jammer) pulses as a reminder that running it exposes you to enemy ELINT; passive fans
    ///         hold steady.
    /// </summary>
    /// <param name="filled">Whether to fill the cone in as well as outline it.</param>
    /// <param name="scratch">The caller's vertex buffer, grown as needed.</param>
    public static void Draw(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorRegionState region, Matrix3x2 gridToView, bool filled, ref Vector2[] scratch)
    {
        var hud = frame.Hud;
        var tint = hud.GetContactColor(region.Type);
        var pulse = region.Emitting ? hud.ConePulse.Eval(frame.CurTime.TotalSeconds, frame.ReducedMotion) : 1f;
        var count = BuildVerts(region, gridToView, frame.WorldToView, ref scratch);

        // The first vertex is the apex: the fan fills the star-shaped cone from it, and the boundary stroke skips it.
        if (filled)
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, scratch.AsSpan(0, count), tint.WithAlpha(hud.ConeFillAlpha * pulse));

        handle.DrawPrimitives(DrawPrimitiveTopology.LineStrip, scratch.AsSpan(1, count - 1), tint.WithAlpha(hud.ConeLineAlpha * pulse));
    }

    /// <summary>
    ///     Fills caller-owned scratch and returns the count (a fresh array per region
    ///         per frame was pure churn); slice draws by the count, the tail may be stale.
    /// </summary>
    public static int BuildVerts(KsSensorRegionState region, Matrix3x2 gridToView, Matrix3x2 worldToView, ref Vector2[] into)
    {
        var count = region.Points.Count;
        Extensions.EnsureLength(ref into, count);

        var apexView = Vector2.Transform(region.Points[0], gridToView);
        into[0] = apexView;

        for (var i = 1; i < count; i++)
        {
            into[i] = region.WorldOffsets
                ? apexView + Vector2.TransformNormal(region.Points[i], worldToView)
                : Vector2.Transform(region.Points[i], gridToView);
        }

        return count;
    }

    // A between-push ease of these polygons was tried and removed: eased cones read
    // as morphing lag on the instrument, so regions draw each push raw.
}
