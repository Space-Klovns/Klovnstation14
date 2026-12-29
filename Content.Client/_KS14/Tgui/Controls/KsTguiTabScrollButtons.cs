using System.Numerics;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     What sits over the tabs of a scrolling <see cref="KsTguiTabs"/>: a scroll button at each end. The fade is not drawn
///         here but is a mask on the tabs themselves, see <see cref="KsTguiTabsMaskRenderer"/>.
/// </summary>
public sealed class KsTguiTabScrollButtons : Control
{
    private readonly Control _leftHost;
    private readonly Control _rightHost;

    /// <summary>
    ///     Raised with -1 for the left button and 1 for the right.
    /// </summary>
    public event Action<float>? OnScroll;

    public KsTguiTabScrollButtons()
    {
        MouseFilter = MouseFilterMode.Ignore;
        LeftButton.OnPressed += _ => OnScroll?.Invoke(-1f);
        RightButton.OnPressed += _ => OnScroll?.Invoke(1f);
        _leftHost = AddHost(LeftButton);
        _rightHost = AddHost(RightButton);
    }

    public KsTguiButton LeftButton { get; } = new() { Icon = KsTguiIcons.AngleLeft, Color = KsTguiColor.Transparent };

    public KsTguiButton RightButton { get; } = new() { Icon = KsTguiIcons.AngleRight, Color = KsTguiColor.Transparent };

    public (bool Left, bool Right) Shown => (_leftHost.Visible, _rightHost.Visible);

    public void Show(bool left, bool right)
    {
        if (_leftHost.Visible != left)
            _leftHost.Visible = left;

        if (_rightHost.Visible != right)
            _rightHost.Visible = right;
    }

    /// <summary>
    ///     Each button is alone in a host, so neither is a button with a sibling after it and gets tgui's 2px margin: the
    ///         scroll buttons have none (.scroll-left, .scroll-right).
    /// </summary>
    private Control AddHost(KsTguiButton button)
    {
        var host = new Control { Visible = false };
        host.AddChild(button);
        AddChild(host);
        return host;
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        foreach (var child in Children)
            child.Measure(Vector2Helpers.Infinity);

        return Vector2.Zero;
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        // position: absolute; top: 0; height: 100% at the left and the right.
        var leftWidth = _leftHost.DesiredSize.X;
        var rightWidth = _rightHost.DesiredSize.X;
        _leftHost.Arrange(UIBox2.FromDimensions(0f, 0f, leftWidth, finalSize.Y));
        _rightHost.Arrange(UIBox2.FromDimensions(finalSize.X - rightWidth, 0f, rightWidth, finalSize.Y));
        return finalSize;
    }
}
