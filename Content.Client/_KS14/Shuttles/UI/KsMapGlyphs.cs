using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Collections;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>The sector map's symbols, in place of upstream's diamonds: a scanned grid, a beacon and the FTL landing spot.</summary>
public static class KsMapGlyphs
{
    /// <summary>
    ///     The scanned-grid marker: four corner brackets around a small centre lozenge,
    ///         appended to the same per-colour batches the stock diamonds ride so the
    ///         IFF tint and the faint fill keep working unchanged. Sized in screen
    ///         pixels off the stock diamond radius, so it keeps the constant on-chart
    ///         footprint across zoom.
    /// </summary>
    public static void AddScannedGrid(List<Vector2> edges, List<Vector2> verts, Vector2 centre, float radiusPx)
    {
        var half = radiusPx * 1.4f;
        var arm = half * 0.5f;
        var lozenge = radiusPx * 0.45f;

        for (var sx = -1; sx <= 1; sx += 2)
        {
            for (var sy = -1; sy <= 1; sy += 2)
            {
                var corner = centre + new Vector2(sx * half, sy * half);

                edges.Add(corner);
                edges.Add(corner - new Vector2(sx * arm, 0f));
                edges.Add(corner);
                edges.Add(corner - new Vector2(0f, sy * arm));
            }
        }

        var top = centre + new Vector2(0f, -lozenge);
        var right = centre + new Vector2(lozenge, 0f);
        var bottom = centre + new Vector2(0f, lozenge);
        var left = centre + new Vector2(-lozenge, 0f);

        edges.Add(top);
        edges.Add(right);
        edges.Add(right);
        edges.Add(bottom);
        edges.Add(bottom);
        edges.Add(left);
        edges.Add(left);
        edges.Add(top);

        // The faint interior fill the stock diamonds had, kept on the lozenge only.
        verts.Add(top);
        verts.Add(right);
        verts.Add(bottom);
        verts.Add(top);
        verts.Add(bottom);
        verts.Add(left);
    }

    /// <summary>
    ///     The beacon glyph: a small open triangle, the classic chart symbol for a
    ///         fixed nav mark, batched like the grid glyphs so the faint interior
    ///         fill keeps working unchanged.
    /// </summary>
    public static void AddBeacon(List<Vector2> edges, List<Vector2> verts, Vector2 centre, float radiusPx)
    {
        var top = centre + new Vector2(0f, -radiusPx);
        var right = centre + new Vector2(radiusPx * 0.866f, radiusPx * 0.5f);
        var left = centre + new Vector2(-radiusPx * 0.866f, radiusPx * 0.5f);

        edges.Add(top);
        edges.Add(right);
        edges.Add(right);
        edges.Add(left);
        edges.Add(left);
        edges.Add(top);

        verts.Add(top);
        verts.Add(right);
        verts.Add(left);
    }

    /// <summary>
    ///     The FTL landing designator: an open footprint box turned to the dialled
    ///         facing with a heading spike off its leading edge, replacing the stock
    ///         diamond so the cursor speaks the instrument's glyph language. The
    ///         colour carries the verdict, Good for clear and Warning for blocked.
    /// </summary>
    public static void DrawFtlDesignator(DrawingHandleScreen handle, Vector2 centre, Angle facing, float radiusPx, Color color)
    {
        var half = radiusPx * 1.2f;

        var box = new ValueList<Vector2>(4)
        {
            centre + facing.RotateVec(new Vector2(-half, -half)),
            centre + facing.RotateVec(new Vector2(half, -half)),
            centre + facing.RotateVec(new Vector2(half, half)),
            centre + facing.RotateVec(new Vector2(-half, half)),
        };

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, box.Span, color.WithAlpha(0.05f));
        handle.DrawPrimitives(DrawPrimitiveTopology.LineLoop, box.Span, color);

        var spikeStart = centre + facing.RotateVec(new Vector2(0f, -half));
        var spikeEnd = centre + facing.RotateVec(new Vector2(0f, -half - radiusPx * 1.6f));
        handle.DrawLine(spikeStart, spikeEnd, color);
    }
}
