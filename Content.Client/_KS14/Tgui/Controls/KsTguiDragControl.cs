using Robust.Client.UserInterface;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     A control whose value is changed by pressing and dragging. The engine only tells a visible control in the tree that the
///         button was let go, so a press has to end when the control is hidden or removed; otherwise merely hovering over it
///         later would go on dragging it.
/// </summary>
public abstract class KsTguiDragControl : Control, IKsTguiTakesMouse
{
    /// <summary>
    ///     Forgets the press, if there is one, and goes back to the settled value without reporting anything.
    /// </summary>
    protected abstract void CancelPress();

    protected override void VisibilityChanged(bool newVisible)
    {
        base.VisibilityChanged(newVisible);

        if (!newVisible)
            CancelPress();
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        CancelPress();
    }
}
