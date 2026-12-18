using System.Numerics;
using Content.Client._KS14.Tgui;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.ZLevel.Mapping;

/// <summary>
///     What a node on <see cref="KsZLevelMappingRail"/> stands for.
/// </summary>
public enum KsZLevelMappingRailNode : byte
{
    /// <summary>
    ///     A level of the stack.
    /// </summary>
    Level,

    /// <summary>
    ///     The level the mapper is on.
    /// </summary>
    Current,

    /// <summary>
    ///     A map that is not a z-level yet.
    /// </summary>
    NotZLevel,

    /// <summary>
    ///     Where a new level would go, above the top or below the bottom.
    /// </summary>
    Slot,
}

/// <summary>
///     The left edge of a row in the z-level mapping window: one stop of a line drawn down through the stack, so the rows
///         read as a side view of it. The line above a level is as long as the level's depth, so a deeper level hangs
///         further below the one above it, and the slots for a new level hang off its ends, dashed.
/// </summary>
public sealed class KsZLevelMappingRail : Control
{
    public const float RailWidth = 22f;

    private const float NodeRadius = 5.5f;
    private const float RingRadius = 9f;
    private const float LineWidth = 2f;
    private const float DashLength = 3f;
    private const float TickLength = 3f;

    private static readonly Color LineColor = KsTguiPalettes.Label;
    private static readonly Color SlotColor = KsTguiPalettes.Label.WithAlpha(0.6f);

    public KsZLevelMappingRail()
    {
        MinWidth = RailWidth;
        VerticalExpand = true;
        MouseFilter = MouseFilterMode.Ignore;
    }

    public KsZLevelMappingRailNode Node { get; set; }

    /// <summary>
    ///     Whether the line goes on up from this node: there is a level, or a slot, above.
    /// </summary>
    public bool LineAbove { get; set; }

    /// <summary>
    ///     Whether the line goes on down from this node.
    /// </summary>
    public bool LineBelow { get; set; }

    /// <summary>
    ///     The space above the node's row, in UI units, which the line crosses. It stands for the level's depth.
    /// </summary>
    public float Gap { get; set; }

    /// <summary>
    ///     The UI units one unit of depth takes, for the ruler's ticks along the line above. Zero draws none.
    /// </summary>
    public float TickSpacing { get; set; }

    /// <summary>
    ///     Whether <see cref="Gap"/> was cut short of the depth: the top of the line is dashed, as a break.
    /// </summary>
    public bool GapShortened { get; set; }

    /// <summary>
    ///     Whether the line above is dashed all the way: it leads up to a slot, not a level.
    /// </summary>
    public bool DashedAbove { get; set; }

    /// <summary>
    ///     Whether the line below is dashed all the way: it leads down to a slot, not a level.
    /// </summary>
    public bool DashedBelow { get; set; }

    /// <summary>
    ///     Where the node sits, from the top, in UI units: the middle of the row below the gap.
    /// </summary>
    public float NodeY => Gap + (Size.Y - Gap) / 2f;

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = UIScale;
        var centreX = PixelSize.X / 2f;
        var nodeY = NodeY * scale;
        var bottom = PixelSize.Y;

        var lineColor = Node == KsZLevelMappingRailNode.Slot ? SlotColor : LineColor;

        if (LineAbove)
        {
            var dashedUntil = GapShortened ? Gap * scale / 2f : 0f;
            if (dashedUntil > 0f)
                DrawDashed(handle, centreX, 0f, dashedUntil, scale, lineColor);

            if (Node == KsZLevelMappingRailNode.Slot || DashedAbove)
                DrawDashed(handle, centreX, dashedUntil, nodeY, scale, SlotColor);
            else
                DrawLine(handle, centreX, dashedUntil, nodeY, scale, lineColor);

            // The ruler: a tick across the gap at each whole unit of depth, counted up from the row.
            if (TickSpacing > 0f && Node != KsZLevelMappingRailNode.Slot)
            {
                for (var tickY = (Gap - TickSpacing) * scale; tickY > dashedUntil + scale; tickY -= TickSpacing * scale)
                {
                    var half = TickLength * scale;
                    handle.DrawRect(new UIBox2(centreX - half, tickY - scale / 2f, centreX + half, tickY + scale / 2f), lineColor);
                }
            }
        }

        if (LineBelow)
        {
            // From a slot, the line leads down to a level that is not there yet.
            if (Node == KsZLevelMappingRailNode.Slot || DashedBelow)
                DrawDashed(handle, centreX, nodeY, bottom, scale, SlotColor);
            else
                DrawLine(handle, centreX, nodeY, bottom, scale, lineColor);
        }

        DrawNode(handle, new Vector2(centreX, nodeY), scale);
    }

    private void DrawNode(DrawingHandleScreen handle, Vector2 centre, float scale)
    {
        switch (Node)
        {
            case KsZLevelMappingRailNode.Current:
                // A ring round the node: "you are here", as a map pin's target.
                handle.DrawCircle(centre, RingRadius * scale, KsTguiPalettes.Good, filled: false);
                handle.DrawCircle(centre, (RingRadius - 1f) * scale, KsTguiPalettes.Good, filled: false);
                handle.DrawCircle(centre, NodeRadius * scale, KsTguiPalettes.Good);
                break;
            case KsZLevelMappingRailNode.Level:
                handle.DrawCircle(centre, NodeRadius * scale, KsTguiPalettes.InputBorder);
                break;
            case KsZLevelMappingRailNode.NotZLevel:
                handle.DrawCircle(centre, NodeRadius * scale, KsTguiPalettes.Average, filled: false);
                break;
            case KsZLevelMappingRailNode.Slot:
                handle.DrawCircle(centre, NodeRadius * scale, KsTguiPalettes.Base);
                handle.DrawCircle(centre, NodeRadius * scale, SlotColor, filled: false);
                var arm = (NodeRadius - 2f) * scale;
                var half = scale / 2f;
                handle.DrawRect(new UIBox2(centre.X - arm, centre.Y - half, centre.X + arm, centre.Y + half), SlotColor);
                handle.DrawRect(new UIBox2(centre.X - half, centre.Y - arm, centre.X + half, centre.Y + arm), SlotColor);
                break;
        }
    }

    private static void DrawLine(DrawingHandleScreen handle, float x, float fromY, float toY, float scale, Color color)
    {
        if (toY <= fromY)
            return;

        var half = LineWidth * scale / 2f;
        handle.DrawRect(new UIBox2(x - half, fromY, x + half, toY), color);
    }

    private static void DrawDashed(DrawingHandleScreen handle, float x, float fromY, float toY, float scale, Color color)
    {
        var dash = DashLength * scale;
        for (var y = fromY; y < toY; y += dash * 2f)
            DrawLine(handle, x, y, MathF.Min(y + dash, toY), scale, color);
    }
}
