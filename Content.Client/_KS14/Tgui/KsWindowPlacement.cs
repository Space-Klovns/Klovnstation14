using System.Numerics;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._KS14.Tgui;

/// <summary>
///     A window's margin box, which must be empty for the window to be resizable. An empty box leaves the window as large as
///         it asks to be, growing right and down from its corner. In a box with a size of its own, a window made smaller than
///         the box is centred in it: it slides away from the edge being dragged instead of shrinking.
/// </summary>
public static class KsWindowPlacement
{
    /// <summary>
    ///     Empties the margin box without moving the window's corner. An axis whose two anchors differ is left alone, as the
    ///         window is meant to stretch along it.
    /// </summary>
    public static void EmptyMarginBox(BaseWindow window)
    {
        if (window.GetValue<float>(LayoutContainer.AnchorLeftProperty) == window.GetValue<float>(LayoutContainer.AnchorRightProperty))
            LayoutContainer.SetMarginRight(window, window.GetValue<float>(LayoutContainer.MarginLeftProperty));

        if (window.GetValue<float>(LayoutContainer.AnchorTopProperty) == window.GetValue<float>(LayoutContainer.AnchorBottomProperty))
            LayoutContainer.SetMarginBottom(window, window.GetValue<float>(LayoutContainer.MarginTopProperty));
    }

    /// <summary>
    ///     Puts the window's top-left corner at a point of its parent, with an empty margin box.
    /// </summary>
    public static void PlaceAt(BaseWindow window, Vector2 topLeft)
    {
        LayoutContainer.SetAnchorPreset(window, LayoutContainer.LayoutPreset.TopLeft);
        LayoutContainer.SetMarginLeft(window, topLeft.X);
        LayoutContainer.SetMarginTop(window, topLeft.Y);
        EmptyMarginBox(window);
    }
}
