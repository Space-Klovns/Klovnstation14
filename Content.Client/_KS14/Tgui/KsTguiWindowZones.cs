using System.Numerics;

namespace Content.Client._KS14.Tgui;

/// <summary>
///     What a press on a window does, by where it lands.
/// </summary>
public enum KsTguiDragZone : byte
{
    None,
    Move,
    Top,
    Bottom,
    Left,
    Right,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>
///     tgui's window handles. The south and east ones are from <c>Window.tsx</c>. tgui has none to the north or west, and
///         these are ours: as thin as its east one, since there they lie over contents and the title bar.
/// </summary>
public static class KsTguiWindowZones
{
    /// <summary>
    ///     The rest of the title bar still moves the window.
    /// </summary>
    public const float TopHandle = 4f;
    public const float RightHandle = 3f;
    private const float LeftHandle = 3f;
    private const float BottomHandle = 6f;
    private const float CornerHandle = 20f;

    public static KsTguiDragZone Classify(Vector2 position, Vector2 size, bool resizable)
    {
        if (resizable)
        {
            if (position.X > size.X - CornerHandle && position.Y > size.Y - CornerHandle)
                return KsTguiDragZone.BottomRight;

            var onTop = position.Y < TopHandle;
            var onBottom = position.Y > size.Y - BottomHandle;
            var onLeft = position.X < LeftHandle;
            var onRight = position.X > size.X - RightHandle;

            // The other corners are the ends of the edges they join, and not a square as tgui's is, which would take presses
            //      meant for the title bar or the contents.
            if (onLeft || onRight)
            {
                if (position.Y < CornerHandle)
                    return onLeft ? KsTguiDragZone.TopLeft : KsTguiDragZone.TopRight;

                if (onLeft && position.Y > size.Y - CornerHandle)
                    return KsTguiDragZone.BottomLeft;

                return onLeft ? KsTguiDragZone.Left : KsTguiDragZone.Right;
            }

            if (onTop)
            {
                if (position.X < CornerHandle)
                    return KsTguiDragZone.TopLeft;

                return position.X > size.X - CornerHandle ? KsTguiDragZone.TopRight : KsTguiDragZone.Top;
            }

            if (onBottom)
                return position.X < CornerHandle ? KsTguiDragZone.BottomLeft : KsTguiDragZone.Bottom;
        }

        return position.Y < KsTguiGeometry.TitleBarHeight ? KsTguiDragZone.Move : KsTguiDragZone.None;
    }
}
