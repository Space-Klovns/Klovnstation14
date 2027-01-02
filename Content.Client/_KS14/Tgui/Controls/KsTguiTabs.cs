using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using static Robust.Client.UserInterface.Controls.BaseButton;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     tgui's Tabs: a row (or column, when <see cref="Vertical"/>) of <see cref="KsTguiTabItem"/>s. Add them in XAML or with
///         <see cref="AddTab"/>. Clicking one selects it and raises <see cref="OnTabSelected"/>, unless
///         <see cref="AutoSelect"/> is off, in which case the owner calls <see cref="Select"/> itself, as a tgui tab
///         that is controlled by its state. The scrolling strip is in <c>KsTguiTabs.Scrolling.cs</c>.
/// </summary>
public sealed partial class KsTguiTabs : BoxContainer
{
    private bool _vertical;
    private bool _fluid;
    private bool _candystripe;
    private Color? _stripeColor;

    /// <summary>
    ///     tgui's <c>--tabs-container-background</c>: the Section colour, black at .33, flattened over the window.
    /// </summary>
    private static readonly Color StripColor = KsTguiPalettes.Translucent(Color.Black, 0.33f, KsTguiPalettes.Base);

    private Control? _watchedParent;
    private Thickness _padding;
    private Thickness _appliedMargin;
    private bool _inSection;

    public KsTguiTabs()
    {
        Orientation = LayoutOrientation.Horizontal;
        _scrollButtons.OnScroll += ScrollByHalf;
        RefreshPadding();
    }

    /// <summary>
    ///     Whether the strip behind the tabs is drawn: it is not inside a Section, whose own colour shows instead.
    /// </summary>
    public bool StripVisible => !_inSection;

    /// <summary>
    ///     The margin the tabs asked for itself, outside the 3px of padding the strip covers. For tests.
    /// </summary>
    public Thickness OuterMargin => new(
        _appliedMargin.Left - _padding.Left,
        _appliedMargin.Top - _padding.Top,
        _appliedMargin.Right - _padding.Right,
        _appliedMargin.Bottom - _padding.Bottom);

    /// <summary>
    ///     Raised when the player clicks a tab.
    /// </summary>
    public event Action<KsTguiTabItem>? OnTabSelected;

    /// <summary>
    ///     Selects the clicked tab itself. Turn off to decide in <see cref="OnTabSelected"/>.
    /// </summary>
    public bool AutoSelect { get; set; } = true;

    /// <summary>
    ///     tgui's <c>candystripe</c> class on every tab: the first, third and so on of the visible tabs are darkened across
    ///         the whole width.
    /// </summary>
    public bool Candystripe
    {
        get => _candystripe;
        set
        {
            _candystripe = value;
            if (value)
                AddStyleClass(KsTguiSheetlet.StyleClassCandystripe);
            else
                RemoveStyleClass(KsTguiSheetlet.StyleClassCandystripe);
        }
    }

    /// <summary>
    ///     Whether a tab is drawn dark: striping is on and it is an odd tab among the visible ones.
    /// </summary>
    public bool IsStriped(KsTguiTabItem tab)
    {
        if (!_candystripe)
            return false;

        var index = 0;
        foreach (var child in Children)
        {
            if (child is not KsTguiTabItem { Visible: true })
                continue;

            if (child == tab)
                return index % 2 == 0;

            index++;
        }

        return false;
    }

    protected override void StylePropertiesChanged()
    {
        base.StylePropertiesChanged();
        _stripeColor = TryGetStyleProperty<Color>(KsTguiSheetlet.StylePropertyCandystripe, out var color) ? color : null;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        if (!_inSection)
        {
            // The padding is part of the strip; Margin holds both it and the gap outside.
            var scale = UIScale;
            var outset = Margin == _appliedMargin ? _padding : new Thickness(
                MathF.Min(_padding.Left, MathF.Max(0f, Margin.Left)),
                MathF.Min(_padding.Top, MathF.Max(0f, Margin.Top)),
                MathF.Min(_padding.Right, MathF.Max(0f, Margin.Right)),
                MathF.Min(_padding.Bottom, MathF.Max(0f, Margin.Bottom)));
            handle.DrawRect(
                new UIBox2(-outset.Left * scale, -outset.Top * scale, PixelWidth + outset.Right * scale, PixelHeight + outset.Bottom * scale),
                StripColor);
        }

        // A masked strip draws them with the tabs, under the mask (RenderChildOverride): in tgui the stripe is the tab's own
        //      background, so it fades with it.
        if (!StripesInsideMask)
            DrawStripes(handle);
    }

    /// <summary>
    ///     Whether the stripes are drawn into the mask's target together with the tabs, and so fade with them, and not by the strip
    ///         itself: striping is on and the strip is <see cref="Masked"/>.
    /// </summary>
    public bool StripesInsideMask => _candystripe && Masked;

    /// <summary>
    ///     The boxes of the darkened tabs, in the strip's pixels.
    /// </summary>
    public IEnumerable<UIBox2> StripeBoxes()
    {
        foreach (var child in Children)
        {
            if (child is not KsTguiTabItem { Visible: true } tab || !IsStriped(tab))
                continue;

            yield return Vertical
                ? new UIBox2(0f, tab.PixelPosition.Y, PixelWidth, tab.PixelPosition.Y + tab.PixelHeight)
                : new UIBox2(tab.PixelPosition.X, 0f, tab.PixelPosition.X + tab.PixelWidth, PixelHeight);
        }
    }

    private void DrawStripes(DrawingHandleScreen handle)
    {
        if (!_candystripe || _stripeColor is not { } color)
            return;

        foreach (var box in StripeBoxes())
            handle.DrawRect(box, color);
    }

    /// <summary>
    ///     Removes every tab. <c>RemoveAllChildren</c> would take the scroll fade and buttons of a <see cref="Scrollable"/>
    ///         strip with them.
    /// </summary>
    public void ClearTabs()
    {
        var tabs = new List<Control>();
        foreach (var child in Children)
        {
            if (child is KsTguiTabItem)
                tabs.Add(child);
        }

        foreach (var tab in tabs)
            RemoveChild(tab);
    }

    public bool Vertical
    {
        get => _vertical;
        set
        {
            _vertical = value;
            Orientation = value ? LayoutOrientation.Vertical : LayoutOrientation.Horizontal;
            RefreshScrollable();
            RefreshPadding();
            foreach (var child in Children)
            {
                if (child is KsTguiTabItem item)
                    item.Vertical = value;
            }
        }
    }

    /// <summary>
    ///     Tabs share the width between them.
    /// </summary>
    public bool Fluid
    {
        get => _fluid;
        set
        {
            _fluid = value;
            foreach (var child in Children)
            {
                if (child is KsTguiTabItem item)
                    item.HorizontalExpand = value && !_vertical;
            }
        }
    }

    public int SelectedIndex
    {
        get
        {
            var index = 0;
            foreach (var child in Children)
            {
                if (child is not KsTguiTabItem item)
                    continue;

                if (item.Selected)
                    return index;

                index++;
            }

            return -1;
        }
    }

    public KsTguiTabItem AddTab(string text, string? icon = null, string? count = null, bool selected = false)
    {
        var item = new KsTguiTabItem { Text = text, Icon = icon, Count = count };
        AddChild(item);
        if (selected)
            Select(item);

        return item;
    }

    /// <summary>
    ///     Marks this tab selected and every other not.
    /// </summary>
    public void Select(KsTguiTabItem selected)
    {
        foreach (var child in Children)
        {
            if (child is KsTguiTabItem item)
                item.Selected = item == selected;
        }
    }

    private void RefreshPadding()
    {
        // tgui: 3px around the tabs, except on the side they run into the content. A scrollable strip has none (padding: 0)
        //      and pads the tabs inside the scrolled area instead.
        _padding = _vertical ? new Thickness(3f, 3f, 0f, 3f) : Scrolling ? default : new Thickness(3f, 3f, 3f, 0f);
        RefreshMargin();
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();

        _watchedParent = Parent;
        if (_watchedParent != null)
        {
            _watchedParent.OnChildAdded += OnSiblingsChanged;
            _watchedParent.OnChildRemoved += OnSiblingsChanged;
        }

        RefreshMargin();
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();

        if (_watchedParent != null)
        {
            _watchedParent.OnChildAdded -= OnSiblingsChanged;
            _watchedParent.OnChildRemoved -= OnSiblingsChanged;
            _watchedParent = null;
        }

        _mask.Release();
    }

    private void OnSiblingsChanged(Control _)
    {
        RefreshMargin();
    }

    /// <summary>
    ///     The padding, plus tgui's margins: 6px under a row of tabs (none when it is the last child), and inside a Section
    ///         that is not fitted, -6px at the sides and, as the first child, at the top (<c>Tabs.scss</c>, "Interoperability
    ///         with sections"). A margin that something else set is left alone.
    /// </summary>
    private void RefreshMargin()
    {
        if (Margin != _appliedMargin && Margin != default)
            return;

        _inSection = false;
        var fittedOnly = true;
        for (var ancestor = Parent; ancestor != null; ancestor = ancestor.Parent)
        {
            if (ancestor is not KsTguiSection section)
                continue;

            _inSection = true;
            fittedOnly &= section.Fitted;
        }

        var isFirst = Parent is { ChildCount: > 0 } parent && parent.GetChild(0) == this;
        var isLast = Parent is { ChildCount: > 0 } parent2 && parent2.GetChild(parent2.ChildCount - 1) == this;

        var outer = default(Thickness);
        if (_inSection && !fittedOnly)
            outer = new Thickness(-6f, isFirst ? -6f : 0f, -6f, 6f);
        else if (!_vertical)
            outer = new Thickness(0f, 0f, 0f, isLast ? 0f : 6f);

        _appliedMargin = new Thickness(
            _padding.Left + outer.Left,
            _padding.Top + outer.Top,
            _padding.Right + outer.Right,
            _padding.Bottom + outer.Bottom);
        Margin = _appliedMargin;
    }

    protected override void ChildAdded(Control newChild)
    {
        base.ChildAdded(newChild);
        if (newChild is not KsTguiTabItem item)
            return;

        // Over the tabs, under nothing: the fade and the buttons come after them.
        if (_scrollButtons.Parent == this)
            _scrollButtons.SetPositionLast();

        item.Vertical = _vertical;
        item.HorizontalExpand = _fluid && !_vertical;
        item.OnPressed += OnItemPressed;
    }

    protected override void ChildRemoved(Control child)
    {
        base.ChildRemoved(child);
        if (child is KsTguiTabItem item)
            item.OnPressed -= OnItemPressed;
    }

    private void OnItemPressed(ButtonEventArgs args)
    {
        if (args.Button is not KsTguiTabItem item)
            return;

        if (AutoSelect)
            Select(item);

        OnTabSelected?.Invoke(item);
    }
}
