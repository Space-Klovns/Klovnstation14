using System.Numerics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Input;

namespace Content.Client._KS14.Tgui;

/// <summary>
///     Gives a <see cref="DefaultWindow"/> tgui's drag behaviour. Its drag rules are the engine's and can't be overridden from
///         out here: it moves by a fixed 25px, and has small corners. So this sits over the window's empty space, takes the
///         presses on the title bar and the bottom right corner, and does the dragging itself. The other edges and corners are
///         left to the engine, which resizes from all four sides.
/// </summary>
/// <remarks>
///     Goes beneath the header row and contents, so that anything they hold is hit first, and a press lands here only on
///         their empty space. It stops the event, so the window never sees it: it brings the window to the front itself.
/// </remarks>
public sealed class KsTguiWindowHandle : Control
{
    /// <summary>
    ///     The engine's resize margin, which it works the sides to. Wider than tgui's, but contents start 6px in.
    /// </summary>
    private const float EngineEdge = 7f;

    private readonly DefaultWindow _window;

    private KsTguiDragZone _drag = KsTguiDragZone.None;
    private Vector2 _offsetTopLeft;
    private Vector2 _offsetBottomRight;

    public KsTguiWindowHandle(DefaultWindow window)
    {
        _window = window;
        MouseFilter = MouseFilterMode.Stop;
    }

    protected override bool HasPoint(Vector2 point)
    {
        // The zones are thresholds from the edges, so anywhere past the bottom right corner classifies as that corner. Hit
        //      testing asks a control about points far outside it, so without this the handle took the mouse from anywhere
        //      diagonally out from the corner.
        if (!base.HasPoint(point))
            return false;

        return KsTguiWindowZones.Classify(point, Size, _window.Resizable) switch
        {
            KsTguiDragZone.BottomRight => true,
            KsTguiDragZone.Move => !_window.Resizable || point.X >= EngineEdge,
            _ => false,
        };
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        _window.MoveToFront();

        _drag = KsTguiWindowZones.Classify(args.RelativePosition, Size, _window.Resizable);
        var pointer = args.PointerLocation.Position / UIScale;
        _offsetTopLeft = pointer - _window.Position;
        _offsetBottomRight = _window.Position + _window.Size - pointer;
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);

        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        _drag = KsTguiDragZone.None;

        // As the window would, had the press reached it.
        UserInterfaceManager.KeyboardFocused?.ReleaseKeyboardFocus();
    }

    protected override void ControlFocusExited()
    {
        base.ControlFocusExited();

        _drag = KsTguiDragZone.None;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);

        if (_window.Parent is not { } parent)
            return;

        switch (_drag)
        {
            case KsTguiDragZone.Move:
                var pointer = Vector2.Clamp(args.GlobalPosition, Vector2.Zero, parent.Size);
                LayoutContainer.SetPosition(_window, pointer - _offsetTopLeft);
                break;

            case KsTguiDragZone.BottomRight:
                var topLeft = _window.Position;
                var right = MathF.Max(args.GlobalPosition.X + _offsetBottomRight.X, topLeft.X + _window.MinSize.X);
                var bottom = MathF.Max(args.GlobalPosition.Y + _offsetBottomRight.Y, topLeft.Y + _window.MinSize.Y);
                _window.SetSize = new Vector2(right, bottom) - topLeft;
                break;

            default:
                var hoveringCorner = KsTguiWindowZones.Classify(args.RelativePosition, Size, _window.Resizable)
                    == KsTguiDragZone.BottomRight;
                DefaultCursorShape = hoveringCorner ? CursorShape.NWSEResize : CursorShape.Arrow;
                break;
        }
    }

    protected override void MouseExited()
    {
        base.MouseExited();

        if (_drag == KsTguiDragZone.None)
            DefaultCursorShape = CursorShape.Arrow;
    }
}
