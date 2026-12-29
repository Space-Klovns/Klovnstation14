using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Tgui.Controls;

// tgui's scrollable Tabs: laying the row out past the strip's edges, and drawing it through the mask that fades them.
public sealed partial class KsTguiTabs
{
    /// <summary>
    ///     tgui's <c>--mask-width</c>, 3.25em of the Tabs' 12px.
    /// </summary>
    public const float MaskWidth = 39f;

    /// <summary>
    ///     Where the fade is fully opaque, and where it starts to be: <c>transparent calc(var(--mask-left) * 0.66)</c> up to
    ///         <c>black var(--mask-left)</c>.
    /// </summary>
    public const float MaskOpaqueFraction = 0.66f;

    /// <summary>
    ///     tgui's <c>--space-s</c>, the padding inside the scrolling strip.
    /// </summary>
    private const float StripPadding = 3f;

    /// <summary>
    ///     A browser's wheel notch.
    /// </summary>
    private const float WheelNotch = 100f;

    private readonly KsTguiTabScroll _scroll = new();
    private readonly KsTguiTabScrollButtons _scrollButtons = new();
    private readonly KsTguiTabsMaskRenderer _mask = new();

    private bool _scrollable;
    private bool _maskDrawn;

    /// <summary>
    ///     The selected tab that was last brought to the middle; null until there has been one.
    /// </summary>
    private KsTguiTabItem? _centredTab;

    /// <summary>
    ///     tgui's <c>scrollable</c>: one row that scrolls sideways with no bar. It fades out at whichever edge has more, with
    ///         a button there to scroll by half the width, the wheel scrolls it, and the selected tab is brought to the middle.
    ///         Not for <see cref="Vertical"/> tabs, as tgui's.
    /// </summary>
    public bool Scrollable
    {
        get => _scrollable;
        set
        {
            if (_scrollable == value)
                return;

            _scrollable = value;
            RefreshScrollable();
        }
    }

    private bool Scrolling => _scrollable && !_vertical;

    /// <summary>
    ///     How far the strip is scrolled, for tests.
    /// </summary>
    public float ScrollOffset => _scroll.Offset;

    /// <summary>
    ///     Where it is scrolling to; the smooth scroll of a button or a newly selected tab gets there over a few frames.
    /// </summary>
    public float ScrollTarget => _scroll.Target;

    /// <summary>
    ///     How much of the left edge fades out: tgui's <c>--mask-left</c>, set while there is more to the left.
    /// </summary>
    public float LeftFade => Scrolling && _scroll.MoreLeft ? MaskWidth : 0f;

    /// <summary>
    ///     How much of the right edge fades out: <c>--mask-right</c>, set while there is more to the right.
    /// </summary>
    public float RightFade => Scrolling && _scroll.MoreRight ? MaskWidth : 0f;

    public KsTguiButton ScrollLeftButton => _scrollButtons.LeftButton;

    public KsTguiButton ScrollRightButton => _scrollButtons.RightButton;

    /// <summary>
    ///     Whether the scroll buttons are showing, for tests: left, then right.
    /// </summary>
    public (bool Left, bool Right) ScrollButtonsShown => _scrollButtons.Shown;

    /// <summary>
    ///     What the mask shader is given for the strip as it is now, in pixels at the current UI scale.
    /// </summary>
    public KsTguiTabsMaskParameters MaskParameters => KsTguiTabsMask.Parameters(LeftFade, RightFade, PixelWidth, UIScale);

    /// <summary>
    ///     Whether the tabs are drawn through the mask: scrolling, with more to scroll on a side.
    /// </summary>
    public bool Masked => LeftFade > 0f || RightFade > 0f;

    protected override void PreRenderChildren(ref ControlRenderArguments args)
    {
        base.PreRenderChildren(ref args);
        _maskDrawn = false;
    }

    /// <summary>
    ///     tgui's <c>mask-image</c> on the scrolling content: all the tabs are drawn into a transparent target the size of the
    ///         strip, which is drawn back through <c>tgui_tabs_mask.swsl</c> in place of them. That happens in place of the
    ///         first tab, so the scroll buttons, which come after, are over it and not masked, as in tgui.
    /// </summary>
    protected override void RenderChildOverride(ref ControlRenderArguments args, int childIndex, Vector2i position)
    {
        if (GetChild(childIndex) is not KsTguiTabItem || !Masked || PixelWidth <= 0 || PixelHeight <= 0)
        {
            base.RenderChildOverride(ref args, childIndex, position);
            return;
        }

        if (_maskDrawn)
            return;

        _maskDrawn = true;

        // The child is placed at the strip's corner plus its own offset, so that gives the corner whatever frame this is
        //      drawn in. Not args.Position or GlobalPixelPosition, which are not it when drawn out of the tree. Nothing
        //      transforms the coordinates here, and content can't: args.CoordinateTransform is a ref field (see below).
        var origin = position - GetChild(childIndex).PixelPosition;
        var handle = args.Handle;
        _mask.Draw(handle, UIBox2i.FromDimensions(origin, PixelSize), MaskParameters, args.Modulate, () => DrawMaskedTabs(handle));
    }

    private void DrawMaskedTabs(IRenderHandle handle)
    {
        DrawStripes(handle.DrawingHandleScreen);

        foreach (var child in Children)
        {
            if (child is not KsTguiTabItem)
                continue;

            // Not a ControlRenderArguments of our own: a client's sandbox can reject its ref fields.
            UserInterfaceManager.RenderControl(handle, child, child.PixelPosition);
        }
    }

    private void RefreshScrollable()
    {
        var scrolling = Scrolling;
        RectClipContent = scrolling;

        // A child only while scrolling, so that nothing counting or clearing the tabs meets it otherwise.
        if (scrolling && _scrollButtons.Parent == null)
            AddChild(_scrollButtons);
        else if (!scrolling && _scrollButtons.Parent != null)
            RemoveChild(_scrollButtons);

        if (!scrolling)
        {
            _scroll.Reset();
            _centredTab = null;
            _scrollButtons.Show(left: false, right: false);
        }

        RefreshPadding();
        InvalidateMeasure();
    }

    private void ScrollByHalf(float direction)
    {
        _scroll.ByHalf(direction);
        InvalidateArrange();
    }

    /// <summary>
    ///     tgui's <c>scrollIntoView({ inline: 'center' })</c> of the selected tab, once there is something to scroll and each
    ///         time the selection moves. The first is immediate and later ones smooth.
    /// </summary>
    private void CentreSelected()
    {
        if (!_scroll.CanScroll)
            return;

        KsTguiTabItem? selected = null;
        var x = StripPadding;
        var centre = 0f;
        foreach (var child in Children)
        {
            if (child is not KsTguiTabItem { Visible: true } tab)
                continue;

            if (tab.Selected && selected == null)
            {
                selected = tab;
                centre = x + tab.DesiredSize.X / 2f;
            }

            x += tab.DesiredSize.X;
        }

        if (selected == null || selected == _centredTab)
            return;

        _scroll.CentreOn(centre, smooth: _centredTab != null);
        _centredTab = selected;
        InvalidateArrange();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (!Scrolling)
            return;

        CentreSelected();
        if (_scroll.Advance(args.DeltaSeconds))
            InvalidateArrange();
    }

    /// <summary>
    ///     tgui's wheel handler: a wheel that moves mostly up and down scrolls the strip sideways, a notch at a time, at once.
    /// </summary>
    protected override void MouseWheel(GUIMouseWheelEventArgs args)
    {
        base.MouseWheel(args);

        if (!Scrolling || !_scroll.CanScroll)
            return;

        var delta = MathF.Abs(args.Delta.Y) > MathF.Abs(args.Delta.X) ? -args.Delta.Y : args.Delta.X;
        _scroll.By(delta * WheelNotch);
        InvalidateArrange();
        args.Handle();
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        if (!Scrolling)
            return base.MeasureOverride(availableSize);

        var width = 0f;
        var height = 0f;
        foreach (var child in Children)
        {
            if (child is not KsTguiTabItem { Visible: true } tab)
                continue;

            tab.Measure(Vector2Helpers.Infinity);
            width += tab.DesiredSize.X;
            height = MathF.Max(height, tab.DesiredSize.Y);
        }

        _scroll.ContentWidth = 2f * StripPadding + width;
        _scrollButtons.Measure(availableSize);

        // The strip can be given less than the tabs need; that is what scrolling is for.
        return new Vector2(MathF.Min(_scroll.ContentWidth, availableSize.X), StripPadding + height);
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        if (!Scrolling)
            return base.ArrangeOverride(finalSize);

        _scroll.SetViewport(finalSize.X);

        var x = StripPadding - _scroll.Offset;
        foreach (var child in Children)
        {
            if (child is not KsTguiTabItem { Visible: true } tab)
                continue;

            tab.Arrange(UIBox2.FromDimensions(x, StripPadding, tab.DesiredSize.X, MathF.Max(0f, finalSize.Y - StripPadding)));
            x += tab.DesiredSize.X;
        }

        _scrollButtons.Show(LeftFade > 0f, RightFade > 0f);
        _scrollButtons.Arrange(UIBox2.FromDimensions(Vector2.Zero, finalSize));
        return finalSize;
    }
}
