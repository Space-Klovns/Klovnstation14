using System.Numerics;
using Content.Client._KS14.Tgui;
using Content.Shared._KS14.Tgui;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;

namespace Content.Client.UserInterface.Controls;

// The parts of the window KsTguiChromeUIController needs.
public partial class FancyWindow
{
    private string? _ksRawTitle;
    private bool _ksChromed;
    private BaseButton? _ksChromeHelpButton;

    /// <summary>
    ///     The tgui chrome's guidebook button, which takes over from <see cref="HelpButton"/> while it's on the window.
    /// </summary>
    public BaseButton? KsChromeHelpButton
    {
        get => _ksChromeHelpButton;
        set
        {
            _ksChromeHelpButton = value;
            KsRefreshHelpButton();
        }
    }

    private void KsRefreshHelpButton()
    {
        var hasGuides = HelpGuidebookIds != null;

        HelpButton.Visible = hasGuides && _ksChromeHelpButton == null;
        if (_ksChromeHelpButton != null)
            _ksChromeHelpButton.Visible = hasGuides;
    }

    /// <summary>
    ///     Whether the tgui chrome is on this window. Changes how it shows its title and where it can be dragged.
    /// </summary>
    public bool KsChromed
    {
        get => _ksChromed;
        set
        {
            _ksChromed = value;
            KsRefreshTitle();
        }
    }

    /// <summary>
    ///     This window's tgui theme (tgui's <c>theme="syndicate"</c>), or null for the UI's own. Takes effect while the tgui
    ///         style is on, and follows the toggle. A <see cref="DefaultWindow"/> is not a <see cref="FancyWindow"/>, and
    ///         takes one with <see cref="KsTguiWindowThemes.KsSetTheme"/>.
    /// </summary>
    public KsTguiWindowTheme? KsTheme
    {
        get => this.KsGetTheme();
        set => this.KsSetTheme(value);
    }

    public PanelContainer KsHeader => WindowHeader;

    public Label KsTitleLabel => WindowTitle;

    public TextureButton KsCloseButton => CloseButton;

    private void KsRefreshTitle()
    {
        WindowTitle.Text = _ksChromed && _ksRawTitle != null ? KsTguiText.FormatTitle(_ksRawTitle) : _ksRawTitle;
    }

    /// <summary>
    ///     Covers the window's edges so contents that stop clicks right up to the border don't take presses meant for the
    ///         resize zones. Asks <see cref="GetDragModeFor"/>, so a window that overrides it keeps its own zones.
    /// </summary>
    private void KsAddEdgeGrip()
    {
        AddChild(new KsWindowEdgeGrip(
            point => (GetDragModeFor(point) & ~DragMode.Move) != DragMode.None
                     && (_ksChromed ? !KsOnTitleBarButton(point) : KsInEdgeStrip(point)),
            point =>
            {
                var mode = GetDragModeFor(point) & ~DragMode.Move;
                return mode switch
                {
                    DragMode.Top or DragMode.Bottom => CursorShape.VResize,
                    DragMode.Left or DragMode.Right => CursorShape.HResize,
                    DragMode.Bottom | DragMode.Left or DragMode.Top | DragMode.Right => CursorShape.NESWResize,
                    DragMode.Bottom | DragMode.Right or DragMode.Top | DragMode.Left => CursorShape.NWSEResize,
                    _ => CursorShape.Arrow,
                };
            }));
    }

    /// <summary>
    ///     The stock zones are 7 wide, which would take most of a scrollbar lying against the edge. They're still there behind
    ///         the grip, wherever the contents leave a gap.
    /// </summary>
    private bool KsInEdgeStrip(Vector2 point)
    {
        const float stripWidth = 3f;

        return point.X <= stripWidth || point.Y <= stripWidth
            || point.X >= Size.X - stripWidth || point.Y >= Size.Y - stripWidth;
    }

    /// <summary>
    ///     Whether a button in the tgui title bar is under the top handle here. The button keeps the press, but for the right
    ///         handle's column, which is the window's all the way up.
    /// </summary>
    private bool KsOnTitleBarButton(Vector2 point)
    {
        if (point.Y >= KsTguiWindowZones.TopHandle || point.X > Size.X - KsTguiWindowZones.RightHandle)
            return false;

        foreach (var child in CloseButton.Parent!.Children)
        {
            if (child is BaseButton { Visible: true } &&
                UIBox2.FromDimensions(child.GlobalPosition - GlobalPosition, child.Size).Contains(point))
                return true;
        }

        return false;
    }

    private DragMode KsTguiDragMode(Vector2 relativeMousePos)
    {
        return KsTguiWindowZones.Classify(relativeMousePos, Size, Resizable) switch
        {
            KsTguiDragZone.Move => DragMode.Move,
            KsTguiDragZone.Top => DragMode.Top,
            KsTguiDragZone.Bottom => DragMode.Bottom,
            KsTguiDragZone.Left => DragMode.Left,
            KsTguiDragZone.Right => DragMode.Right,
            KsTguiDragZone.TopLeft => DragMode.Top | DragMode.Left,
            KsTguiDragZone.TopRight => DragMode.Top | DragMode.Right,
            KsTguiDragZone.BottomLeft => DragMode.Bottom | DragMode.Left,
            KsTguiDragZone.BottomRight => DragMode.Bottom | DragMode.Right,
            _ => DragMode.None,
        };
    }
}
