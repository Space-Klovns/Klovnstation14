using System.Globalization;
using System.Numerics;
using Content.Client._KS14.Tgui.Backdrop;
using Content.Shared.Localizations;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Timing;
using XColor = Robust.Shared.Maths.Color;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     tgui-core's Slider (<c>Slider.js</c>, <c>Slider.scss</c>), a <c>ProgressBar</c> you drag: the bar fills to the value, a
///         light line with a small pointer under it marks it, and the value is written inside, right-aligned. Press and drag
///         sideways to change it, relative to the press, by <see cref="Step"/> for every <see cref="StepPixelSize"/> pixels,
///         with the number in a box above the line while the value has moved. <see cref="OnChanged"/> is raised when the
///         button is let go. A click (a press let go within a tenth of a second) turns the bar into a text box with everything
///         selected, where Enter commits, Escape reverts and losing the focus commits. The drag is <c>DraggableControl</c>
///         with the matrix [1, 0], on the same numbers as the knob's (<see cref="KsTguiKnobMath"/>).
/// </summary>
/// <remarks>
///     The popup is a control of its own, in the popup layer, like the knob's: <see cref="PopupControl"/> is where a
///         backdrop blur goes.
/// </remarks>
public sealed class KsTguiSlider : KsTguiDragValueControl
{
    /// <summary>
    ///     <c>--button-height</c>, 1.667em, the bar's minimum height.
    /// </summary>
    private const float MinHeightPixels = 20f;

    /// <summary>
    ///     <c>--space-m</c>, the bar's padding at the sides.
    /// </summary>
    private const float TextPadding = 6f;

    private const float BorderLayoutPixels = 1f;

    /// <summary>
    ///     <c>--progress-bar-transition</c>.
    /// </summary>
    public const float TransitionSeconds = 1f;

    /// <summary>
    ///     <c>.Slider .NumberInput__input</c> is <c>inset: 2px</c> from the padding box.
    /// </summary>
    private const float EditInset = 2f;

    /// <summary>
    ///     <c>--border-thickness-small</c>, 0.34 of half an em: the cursor line's width.
    /// </summary>
    public const float CursorWidth = 2.04f;

    /// <summary>
    ///     The pointer under the cursor: a 2.04px square turned 45 degrees, shifted down by half its side and scaled by 4,
    ///         so a triangle with a half base of this and the same height again, the base below the bar.
    /// </summary>
    public const float PointerHalfBase = CursorWidth * 1.41421356f / 2f * 4f;

    /// <summary>
    ///     How far below the bar's padding box the pointer's base is: the square's centre starts half a side above the
    ///         box's bottom, and is moved down by half a side, scaled by 4, which is 1.5 sides in all.
    /// </summary>
    public const float PointerBaseDrop = CursorWidth * 1.5f;

    /// <summary>
    ///     <c>top: -2em</c> of the popup, from the top of the padding box.
    /// </summary>
    private const float PopupRise = 24f;

    /// <summary>
    ///     <c>--slider-disabled-opacity</c>.
    /// </summary>
    private const float DisabledOpacity = 0.5f;

    /// <summary>
    ///     The wide fill's opacity, <c>.4</c>, which shows where <see cref="FillValue"/> is when it differs from the value.
    /// </summary>
    private const float WideFillOpacity = 0.4f;

    private readonly KsTguiAnimatedNumber _label;
    private readonly KsTguiStyleBox _border = new(XColor.Black.WithAlpha(0f), 2f) { BorderThickness = new Thickness(1f) };
    private readonly KsTguiStyleBox _cursorBox = new(XColor.White, CursorWidth / 2f);

    private readonly DrawVertexUV2DColor[] _pointer = new DrawVertexUV2DColor[PointerVertexCount];

    // The window theme's, from style properties; the default theme's where the sheet doesn't say.
    private XColor _defaultElement = KsTguiColors.Element(KsTguiColor.Default);
    private XColor _backdrop = XColor.Black.WithAlpha(0f);
    private XColor _windowBase = KsTguiPalettes.Base;

    // Each transition runs from what was shown when its target changed, as a CSS transition does. The fills' width and colour
    //      use CSS's default timing function (ease), the border's colour ease-out; nothing transitions during a drag.
    private Eased _mainFill;
    private Eased _wideFill;
    private EasedColor _fillColor = new(KsTguiProgressBar.EaseDefault);
    private EasedColor _borderColor = new(KsTguiProgressBar.EaseOut);
    private bool _framed;

    private bool _animated;
    private bool _hasOutsideValue;
    private Control? _content;

    public KsTguiSlider()
    {
        DefaultCursorShape = CursorShape.HResize;
        HorizontalExpand = true;

        _label = new KsTguiAnimatedNumber { Align = Label.AlignMode.Right, Instant = true };
        _label.MouseFilter = MouseFilterMode.Ignore;
        AddChild(_label);

        // .NumberInput__input: no border, 0 var(--space-m) of padding, over the bar.
        AddChild(Edit);

        RefreshLabel();
        Retarget(snap: true);
    }

    /// <summary>
    ///     tgui's <c>animated</c>: a value set from outside eases to its number in the bar instead of changing at once. A
    ///         dragged one never does.
    /// </summary>
    public bool Animated
    {
        get => _animated;
        set
        {
            _animated = value;
            RefreshLabel();
        }
    }

    /// <summary>
    ///     tgui's <c>children</c>: shown in the bar's content in place of the value.
    /// </summary>
    public Control? Content
    {
        get => _content;
        set
        {
            if (_content != null)
                RemoveChild(_content);

            _content = value;
            if (value != null)
            {
                AddChild(value);
                value.SetPositionInParent(1);
            }

            _label.Visible = value == null;
            InvalidateMeasure();
        }
    }

    /// <summary>
    ///     tgui shows the popup when the drag next re-renders the bar, which is when the value first changes. Never while it is
    ///         being typed in.
    /// </summary>
    public bool PopupVisible => IsPressed && Moved && !IsEditing;

    /// <summary>
    ///     The popup, a control of its own in the popup layer while <see cref="PopupVisible"/>.
    /// </summary>
    public Control PopupControl => Popup;

    /// <summary>
    ///     The text in the bar.
    /// </summary>
    public string? ShownText => _label.Text;

    /// <summary>
    ///     Where the value is in the range, clamped: how far the cursor is across.
    /// </summary>
    public float CursorFraction => Math.Clamp(KsTguiKnobMath.Scale(Value, MinValue, MaxValue), 0f, 1f);

    /// <summary>
    ///     Where the fill ends, as tgui's <c>$</c> and <c>B</c>: the value's and the fill value's (or the value's again).
    /// </summary>
    public float FillFraction => Math.Clamp(KsTguiKnobMath.Scale(FillValue ?? Value, MinValue, MaxValue), 0f, 1f);

    public float DisplayedMainFill => _mainFill.Displayed;

    public float DisplayedWideFill => _wideFill.Displayed;

    public XColor DisplayedFillColor => _fillColor.Displayed;

    public XColor DisplayedBorderColor => _borderColor.Displayed;

    /// <summary>
    ///     The colour name that decides the bar: <see cref="Color"/>, else the first range that holds the value the bar
    ///         fills to, ends included, else the default.
    /// </summary>
    public KsTguiColor ResolvedColor
    {
        get
        {
            if (Color is { } name)
                return name;

            return RangeColor(FillValue ?? SettledValue) ?? KsTguiColor.Default;
        }
    }

    protected override float DragSign => 1f; // The matrix is [1, 0]: right is more.

    protected override float DragLength => Size.X;

    public override void SetValue(float value)
    {
        base.SetValue(value);
        _hasOutsideValue = true;
    }

    protected override void OnPressStarted() => OnShownValueChanged();

    protected override void OnShownValueChanged()
    {
        RefreshLabel();
        Retarget();
    }

    protected override void OnTextFormatChanged() => RefreshLabel();

    protected override void OnLookChanged() => Retarget();

    protected override void OnDisabledChanged() => Modulate = XColor.White.WithAlpha(Disabled ? DisabledOpacity : 1f);

    private void RefreshLabel()
    {
        // The window's first value is what it opens on, not a change to ease across, and a drag never eases.
        _label.Instant = !_animated || IsPressed || !_hasOutsideValue;
        _label.Format = FormatValue;
        _label.Value = Value;
        InvalidateMeasure();
    }

    private void ShowPopup()
    {
        RefreshPopupText();

        var popupRoot = Root?.PopupRoot ?? UserInterfaceManager.PopupRoot;
        if (Popup.Parent == null)
        {
            // tgui blurs what is behind the value.
            Popup.Backdrop = UserInterfaceManager.GetUIController<KsTguiBackdropUIController>();
            popupRoot.AddChild(Popup);
        }

        Popup.Measure(Vector2.PositiveInfinity);
        var popupSize = Popup.DesiredSize;
        var rootSize = popupRoot.Size;

        // Centred on the cursor, 2em above the padding box's top; below the bar when there is no room above, and kept
        //      inside the window sideways.
        var cursorX = GlobalPosition.X + BorderLayoutPixels + (Size.X - 2f * BorderLayoutPixels) * CursorFraction;
        var x = cursorX - popupSize.X / 2f;
        var y = GlobalPosition.Y + BorderLayoutPixels - PopupRise;
        if (y < 0f)
            y = GlobalPosition.Y + Size.Y + PopupRise / 4f;

        if (rootSize.X > popupSize.X)
            x = Math.Clamp(x, 0f, rootSize.X - popupSize.X);

        LayoutContainer.SetPosition(Popup, new Vector2(x, y));
    }

    protected override void HidePopup()
    {
        if (Popup.Parent != null)
            Popup.Orphan();
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        Popup.ReleaseBackdrop();
        HidePopup();
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function != EngineKeyFunctions.UIClick || Disabled || IsEditing)
            return;

        BeginPress(args.PointerLocation.Position.X / UIScale);
        args.Handle();
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);

        if (IsPressed)
            DragTo(args.GlobalPosition.X);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        _framed = true;
        Advance(args.DeltaSeconds);
        AdvanceTransitions(args.DeltaSeconds);

        if (PopupVisible)
            ShowPopup();
    }

    /// <summary>
    ///     Moves the fills' and the border's transitions on. Nothing changes once they have settled.
    /// </summary>
    public void AdvanceTransitions(float frameSeconds)
    {
        _framed = true;
        _mainFill.Advance(frameSeconds);
        _wideFill.Advance(frameSeconds);
        _fillColor.Advance(frameSeconds);
        _borderColor.Advance(frameSeconds);
    }

    /// <summary>
    ///     Whether any transition is still running.
    /// </summary>
    public bool Transitioning => _mainFill.Running || _wideFill.Running || _fillColor.Running || _borderColor.Running;

    private void Retarget(bool snap = false)
    {
        var colorName = ResolvedColor;
        var element = colorName == KsTguiColor.Default ? _defaultElement : KsTguiColors.Element(colorName);

        var scale = Math.Clamp(KsTguiKnobMath.Scale(Value, MinValue, MaxValue), 0f, 1f);
        var fill = FillFraction;

        // .ProgressBar__fill--animated is on the wide fill only with a fill value, and on both only while not dragging.
        var animated = !snap && _framed && !IsPressed;
        _mainFill.Set(MathF.Min(fill, scale), animated);
        _wideFill.Set(MathF.Max(fill, scale), animated && FillValue != null);
        _fillColor.Set(element, animated);

        // The border is always eased, even through a drag.
        _borderColor.Set(element, !snap && _framed);
    }

    protected override void StylePropertiesChanged()
    {
        base.StylePropertiesChanged();

        _defaultElement = TryGetStyleProperty<XColor>(KsTguiSheetlet.StylePropertyProgressColor, out var element)
            ? element
            : KsTguiColors.Element(KsTguiColor.Default);
        _backdrop = TryGetStyleProperty<XColor>(KsTguiSheetlet.StylePropertyProgressBackdrop, out var backdrop)
            ? backdrop
            : XColor.Black.WithAlpha(0f);
        _windowBase = TryGetStyleProperty<XColor>(KsTguiSheetlet.StylePropertyWindowBase, out var windowBase)
            ? windowBase
            : KsTguiPalettes.Base;

        // A theme change is not a value changing: the colour lands at once.
        Retarget(snap: true);
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        var inset = BorderLayoutPixels + TextPadding;
        var content = _content ?? _label;
        content.Measure(new Vector2(MathF.Max(0f, availableSize.X - 2f * inset), availableSize.Y));
        Edit.Measure(Vector2.PositiveInfinity);
        return new Vector2(content.DesiredSize.X + 2f * inset, MathF.Max(MinHeightPixels, content.DesiredSize.Y));
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var inset = BorderLayoutPixels + TextPadding;
        var content = _content ?? _label;
        var contentHeight = MathF.Min(finalSize.Y, content.DesiredSize.Y);
        content.Arrange(UIBox2.FromDimensions(inset, (finalSize.Y - contentHeight) / 2f,
            MathF.Max(0f, finalSize.X - 2f * inset), contentHeight));

        var editInset = BorderLayoutPixels + EditInset;
        Edit.Arrange(new UIBox2(editInset, editInset, MathF.Max(editInset, finalSize.X - editInset),
            MathF.Max(editInset, finalSize.Y - editInset)));
        return finalSize;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var box = PixelSizeBox;
        var border = MathF.Max(1f, MathF.Round(UIScale));

        if (_backdrop.A > 0f)
            handle.DrawRect(box, _backdrop);

        // Drawn once before it is laid out, at no size: the inner box would invert.
        if (box.Width < 2f * border || box.Height < 2f * border)
            return;

        var inner = new UIBox2(box.Left + border, box.Top + border, box.Right - border, box.Bottom - border);

        // The wide fill is the fill colour at .4 under the real one; where they are the same width it is covered.
        var wideRight = inner.Left + inner.Width * _wideFill.Displayed;
        if (wideRight > inner.Left)
        {
            var wide = KsTguiPalettes.Translucent(_fillColor.Displayed, WideFillOpacity, _windowBase);
            handle.DrawRect(new UIBox2(inner.Left, inner.Top, wideRight, inner.Bottom), wide);
        }

        var mainRight = inner.Left + inner.Width * _mainFill.Displayed;
        if (mainRight > inner.Left)
            handle.DrawRect(new UIBox2(inner.Left, inner.Top, mainRight, inner.Bottom), _fillColor.Displayed);

        _border.BorderColor = _borderColor.Displayed;
        _border.Draw(handle, box, UIScale);

        // The cursor line is centred on the value, and the text and everything drawn after are over it.
        var cursorX = inner.Left + inner.Width * CursorFraction;
        var half = CursorWidth * UIScale / 2f;
        _cursorBox.Draw(handle, new UIBox2(cursorX - half, inner.Top, cursorX + half, inner.Bottom), UIScale);

        if (Disabled || IsEditing)
            return;

        // Its pointer, an upright triangle with its base below the bar.
        var baseY = inner.Bottom + PointerBaseDrop * UIScale;
        var apexY = baseY - PointerHalfBase * UIScale;
        var halfBase = PointerHalfBase * UIScale;
        WritePointer(_pointer, new Vector2(cursorX, apexY), halfBase, baseY, XColor.White * handle.Modulate);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White, _pointer);
    }

    /// <summary>
    ///     How far the pointer's soft edge reaches either side of its true outline, in device pixels: the same one-pixel fringe
    ///         as <see cref="KsTguiStyleBox"/>'s corners.
    /// </summary>
    public const float PointerSoftness = 0.5f;

    /// <summary>
    ///     The solid triangle, then three quads (two triangles each) between its edge and the soft edge.
    /// </summary>
    public const int PointerVertexCount = 3 + 3 * 6;

    /// <summary>
    ///     The pointer as triangles, anti-aliased as the style box's rounded corners are: the solid triangle is inset by
    ///         <see cref="PointerSoftness"/> from the true outline, and a strip fades from full alpha there to none
    ///         <see cref="PointerSoftness"/> outside it, so the edge is a one-pixel ramp centred on the outline. Both loops are
    ///         the true triangle scaled about its incentre, which moves every edge by the same distance.
    /// </summary>
    /// <param name="vertices">At least <see cref="PointerVertexCount"/> long.</param>
    /// <param name="apex">The top of the upright triangle.</param>
    /// <param name="halfBase">Half its base.</param>
    /// <param name="baseY">Where the base is.</param>
    /// <param name="color">The colour, already carrying the draw's modulate.</param>
    public static void WritePointer(DrawVertexUV2DColor[] vertices, Vector2 apex, float halfBase, float baseY, XColor color)
    {
        var height = baseY - apex.Y;
        var leg = MathF.Sqrt(halfBase * halfBase + height * height);
        var inradius = halfBase * height / (halfBase + leg);

        // Too small to inset: a plain triangle, with the rest of the array degenerate.
        var inset = inradius > PointerSoftness ? (inradius - PointerSoftness) / inradius : 1f;
        var outset = (inradius + PointerSoftness) / inradius;
        var incentre = new Vector2(apex.X, baseY - inradius);

        // Not arrays: this runs every frame.
        Vector2 Corner(int i, float scale)
        {
            var corner = i switch
            {
                0 => apex,
                1 => new Vector2(apex.X + halfBase, baseY),
                _ => new Vector2(apex.X - halfBase, baseY),
            };
            return incentre + (corner - incentre) * scale;
        }

        var clear = color.WithAlpha(0f);
        var written = 0;
        for (var i = 0; i < 3; i++)
            vertices[written++] = new DrawVertexUV2DColor(Corner(i, inset), Vector2.Zero, color);

        for (var i = 0; i < 3; i++)
        {
            var next = (i + 1) % 3;
            vertices[written++] = new DrawVertexUV2DColor(Corner(i, inset), Vector2.Zero, color);
            vertices[written++] = new DrawVertexUV2DColor(Corner(i, outset), Vector2.Zero, clear);
            vertices[written++] = new DrawVertexUV2DColor(Corner(next, outset), Vector2.Zero, clear);
            vertices[written++] = new DrawVertexUV2DColor(Corner(i, inset), Vector2.Zero, color);
            vertices[written++] = new DrawVertexUV2DColor(Corner(next, outset), Vector2.Zero, clear);
            vertices[written++] = new DrawVertexUV2DColor(Corner(next, inset), Vector2.Zero, color);
        }
    }

    /// <summary>
    ///     A number that eases to its target over <see cref="TransitionSeconds"/>, from what it showed when the target changed.
    /// </summary>
    private struct Eased
    {
        private float _from;
        private float _to;
        private float _elapsed;
        private bool _set;

        public readonly bool Running => _elapsed < TransitionSeconds;

        public readonly float Displayed =>
            Running ? _from + (_to - _from) * KsTguiProgressBar.EaseDefault(_elapsed / TransitionSeconds) : _to;

        public void Set(float target, bool animated)
        {
            if (!_set || !animated)
            {
                _set = true;
                _from = _to = target;
                _elapsed = TransitionSeconds;
                return;
            }

            if (target == _to)
                return;

            _from = Displayed;
            _to = target;
            _elapsed = 0f;
        }

        public void Advance(float seconds)
        {
            if (Running)
                _elapsed = MathF.Min(TransitionSeconds, _elapsed + seconds);
        }
    }

    private struct EasedColor
    {
        private readonly Func<float, float> _ease;
        private XColor _from;
        private XColor _to;
        private float _elapsed;
        private bool _set;

        public EasedColor(Func<float, float> ease)
        {
            _ease = ease;
        }

        public readonly bool Running => _elapsed < TransitionSeconds;

        public readonly XColor Displayed
        {
            get
            {
                if (!Running)
                    return _to;

                // CSS interpolates colours component by component, in sRGB.
                var t = (_ease ?? KsTguiProgressBar.EaseDefault)(_elapsed / TransitionSeconds);
                return new XColor(_from.R + (_to.R - _from.R) * t, _from.G + (_to.G - _from.G) * t,
                    _from.B + (_to.B - _from.B) * t, _from.A + (_to.A - _from.A) * t);
            }
        }

        public void Set(XColor target, bool animated)
        {
            if (!_set || !animated)
            {
                _set = true;
                _from = _to = target;
                _elapsed = TransitionSeconds;
                return;
            }

            if (target == _to)
                return;

            _from = Displayed;
            _to = target;
            _elapsed = 0f;
        }

        public void Advance(float seconds)
        {
            if (Running)
                _elapsed = MathF.Min(TransitionSeconds, _elapsed + seconds);
        }
    }
}
