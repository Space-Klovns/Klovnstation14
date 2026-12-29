using Content.Client._KS14.Tgui.Backdrop;
using System.Globalization;
using System.Numerics;
using Content.Shared.Localizations;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Timing;
using XColor = Robust.Shared.Maths.Color;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     tgui-core's Knob: a dark cap with a light cursor line that turns with the value, inside a ring that sweeps 270 degrees
///         and shows how far the value is, in a colour. Press and drag up or down to change the value, relative to where it
///         was pressed, by <see cref="Step"/> for every <see cref="StepPixelSize"/> pixels; the number shows in a box above
///         it while dragging. <see cref="OnChanged"/> is raised when the button is let go. A click is a press let go within a
///         tenth of a second: it turns the knob into a text box with everything selected, where Enter commits, Escape
///         reverts, and losing focus commits. Drawn as triangles in device pixels with soft edges, so it stays sharp at any UI
///         scale. The drag is <c>DraggableControl</c> with the matrix [0, -1], and its numbers are in
///         <see cref="KsTguiKnobMath"/>.
/// </summary>
public sealed class KsTguiKnob : KsTguiDragValueControl
{
    /// <summary>
    ///     The ring's alpha when it is the theme's colour: <c>--input-border-color</c> is at .75.
    /// </summary>
    private const float DefaultRingAlpha = 0.75f;

    /// <summary>
    ///     <c>contentOffset</c> of the popup's Floating.
    /// </summary>
    private const float PopupOffset = 6f;

    /// <summary>
    ///     The gap between the dial and the readout under it, in virtual pixels.
    /// </summary>
    private const float ReadoutGap = 2f;

    private readonly KsTguiAnimatedNumber _readout;
    private readonly KsTguiScaleHost _popupHost;
    private readonly KsTguiFloatingTransition _popupTransition = new();

    private readonly KsTguiKnobDial _dial = new();

    // The window theme's, from style properties; the default theme's where the sheet doesn't say.
    private XColor _ring = KsTguiPalettes.InputBorder;
    private XColor _windowBase = KsTguiPalettes.Base;

    private float _knobSize = 1f;
    private bool _bipolar;
    private bool _showValue;

    public KsTguiKnob()
    {
        DefaultCursorShape = CursorShape.VResize;

        // The value under the knob, in the label style of tgui's LabeledControls. It is added first so the edit box, which
        //      opens in its place, is drawn over it.
        _readout = new KsTguiAnimatedNumber { FontColorOverride = KsTguiPalettes.Label, Align = Label.AlignMode.Center, Visible = false };
        _readout.Format = FormatValue;
        AddChild(_readout);

        // The box is as wide as what is typed in it, so a long number is never cut off at the left.
        Edit.OnTextChanged += _ => InvalidateArrange();
        AddChild(Edit);

        // tgui's Floating scales and fades its content in and out, about the edge nearest the knob (the bottom, for a popup
        //      above it). The host does that, and blurs what is behind the panel at the scale and fade it has, so the panel
        //      has no blur of its own.
        _popupHost = new KsTguiScaleHost { MouseFilter = MouseFilterMode.Ignore, Radius = PopupRadius, PivotBottom = true };
        _popupHost.AddChild(Popup);
    }

    /// <summary>
    ///     The value written under the knob. tgui-core's Knob has no such readout (the number is only in the popup while
    ///         dragging), so this is off by default. It counts to a new value like tgui's <c>AnimatedNumber</c> and is live
    ///         while dragging, which is why the drag popup is not shown with it. Clicking it opens the typing box in its place.
    /// </summary>
    public bool ShowValue
    {
        get => _showValue;
        set
        {
            if (_showValue == value)
                return;

            _showValue = value;
            _readout.Visible = value;
            ToolTip = value ? Loc.GetString("ks-tgui-knob-type-value") : null;
            SyncReadout();
            InvalidateMeasure();
        }
    }

    /// <summary>
    ///     The label that writes the value under the knob.
    /// </summary>
    public KsTguiAnimatedNumber Readout => _readout;

    private UIBox2 _arrangedReadoutBox;

    /// <summary>
    ///     The knob's side, in virtual pixels. The readout is under this square.
    /// </summary>
    public float KnobSide => KsTguiKnobMath.BaseSize * _knobSize;

    /// <summary>
    ///     Where the readout sits, in this control's own pixels. The typing box opens in the same row but anchored to the dial's
    ///         right edge, and grows to the left as the number needs room.
    /// </summary>
    public UIBox2 ReadoutBox
    {
        get
        {
            // Centred under the dial, and wider than it when the number is: the text spills to both sides.
            var (left, width) = KsTguiSpill.Span(KnobSide, WidestTextWidth());
            return UIBox2.FromDimensions(left, KnobSide + ReadoutGap, width, ReadoutHeight);
        }
    }

    private float ReadoutHeight
    {
        get
        {
            _readout.Measure(Vector2.PositiveInfinity);
            Edit.Measure(Vector2.PositiveInfinity);
            return MathF.Max(_readout.DesiredSize.Y, Edit.DesiredSize.Y);
        }
    }

    /// <summary>
    ///     tgui's <c>size</c>: the knob's <c>font-size</c> in ems, which everything about it is measured in.
    /// </summary>
    public float KnobSize
    {
        get => _knobSize;
        set
        {
            _knobSize = value > 0f ? value : 1f;
            InvalidateMeasure();
        }
    }

    /// <summary>
    ///     The ring fills from the middle of the dial rather than the left.
    /// </summary>
    public bool Bipolar
    {
        get => _bipolar;
        set => _bipolar = value;
    }

    /// <summary>
    ///     tgui shows the popup when the drag next re-renders the knob, which is when the value first changes.
    /// </summary>
    public bool PopupVisible => IsPressed && Moved && !_showValue;

    public Control PopupControl => _popupHost;

    /// <summary>
    ///     The panel holding the value, inside <see cref="PopupControl"/>.
    /// </summary>
    public KsTguiBackdropPanel PopupPanel => Popup;

    /// <summary>
    ///     Floating's open and close transition, which outlasts <see cref="PopupVisible"/> by 0.2 s on the way out.
    /// </summary>
    public KsTguiFloatingTransition PopupTransition => _popupTransition;

    /// <summary>
    ///     The colour of the range that holds the value the ring shows; null when none does.
    /// </summary>
    public KsTguiColor? MatchingRange() => RangeColor(FillValue ?? Value);

    /// <summary>
    ///     The colour name that decides the ring: <see cref="Color"/>, else the matching range, else null for the theme's.
    ///         Names that tgui has no ring colour for (default, caution, danger, transparent) are the theme's too.
    /// </summary>
    public KsTguiColor? RingColorName
    {
        get
        {
            var name = Color ?? MatchingRange();
            return name is KsTguiColor.Default or KsTguiColor.Caution or KsTguiColor.Danger or KsTguiColor.Transparent ? null : name;
        }
    }

    /// <summary>
    ///     The ring's colour at full opacity.
    /// </summary>
    public XColor RingColor => RingColorName is { } name ? KsTguiColors.Shade(name, 0f) : _ring.WithAlpha(DefaultRingAlpha);

    /// <summary>
    ///     Where the cursor points, in degrees from straight up.
    /// </summary>
    public float CursorDegrees => KsTguiKnobMath.CursorDegrees(Value, MinValue, MaxValue);

    /// <summary>
    ///     Where the ring's fill starts and how far it sweeps, in degrees clockwise from 3 o'clock; negative sweeps go
    ///         counter-clockwise.
    /// </summary>
    public (float Start, float Sweep) FillArc =>
        KsTguiKnobMath.FillArc(KsTguiKnobMath.Scale(FillValue ?? Value, MinValue, MaxValue), _bipolar);

    protected override float DragSign => -1f; // The matrix is [0, -1]: up is more.

    protected override float DragLength => KnobSide;

    protected override void OnShownValueChanged() => SyncReadout();

    protected override void OnTextFormatChanged() => _readout.Format = FormatValue;

    // Hidden by Modulate, not Visible, so the layout holds.
    protected override void OnEditingChanged() => _readout.Modulate = IsEditing ? XColor.Transparent : XColor.White;

    /// <summary>
    ///     Puts the value on the readout: eased to while it is the settled one, at once while the player is dragging.
    /// </summary>
    private void SyncReadout()
    {
        if (!_showValue)
            return;

        _readout.Instant = IsPressed;
        _readout.Value = IsPressed ? LiveValue : SettledValue;
    }

    /// <summary>
    ///     Whether a point at this height from the control's top is on the readout rather than the dial.
    /// </summary>
    public bool IsOverReadout(float relativeY)
    {
        return _showValue && relativeY >= KnobSide + ReadoutGap / 2f;
    }

    /// <summary>
    ///     A click on the readout: opens the typing box in its place, with everything selected. Nothing is reported until it
    ///         is committed.
    /// </summary>
    public void ClickReadout()
    {
        if (!_showValue || Disabled || IsEditing || IsPressed)
            return;

        BeginEditing();
    }

    private void ShowPopup()
    {
        RefreshPopupText();

        var popupRoot = Root?.PopupRoot ?? UserInterfaceManager.PopupRoot;
        if (_popupHost.Parent == null)
        {
            // tgui blurs what is behind the value.
            _popupHost.Backdrop = UserInterfaceManager.GetUIController<KsTguiBackdropUIController>();
            popupRoot.AddChild(_popupHost);
        }

        _popupTransition.SetOpen(true);

        _popupHost.Measure(Vector2.PositiveInfinity);
        var popupSize = _popupHost.DesiredSize;
        var rootSize = popupRoot.Size;

        // Above the knob, centred, and below it when there is no room above; kept inside the window.
        var x = GlobalPosition.X + (Size.X - popupSize.X) / 2f;
        var y = GlobalPosition.Y - PopupOffset - popupSize.Y;
        _popupHost.PivotBottom = y >= 0f;
        if (y < 0f)
            y = GlobalPosition.Y + Size.Y + PopupOffset;

        if (rootSize.X > popupSize.X)
            x = Math.Clamp(x, 0f, rootSize.X - popupSize.X);

        LayoutContainer.SetPosition(_popupHost, new Vector2(x, y));
    }

    /// <summary>
    ///     Closes the popup the way tgui's Floating does: it fades and shrinks for 0.2 s and is removed when that is over. Opened
    ///         again meanwhile it turns round from where it got to.
    /// </summary>
    protected override void HidePopup()
    {
        _popupTransition.SetOpen(false);
    }

    /// <summary>
    ///     Moves the popup's transition on and puts what it says on the host; takes the host out once it has closed.
    /// </summary>
    public void AdvancePopup(float seconds)
    {
        if (_popupHost.Parent == null)
            return;

        _popupTransition.Advance(seconds);
        _popupHost.Scale = _popupTransition.Scale;
        _popupHost.Modulate = XColor.White.WithAlpha(_popupTransition.Alpha);

        if (!_popupTransition.Open && _popupTransition.Settled)
            RemovePopup();
    }

    private void RemovePopup()
    {
        _popupTransition.Reset();
        _popupHost.Scale = 1f;
        _popupHost.Modulate = XColor.White;

        if (_popupHost.Parent != null)
            _popupHost.Orphan();

        _popupHost.ReleaseBackdrop();
        Popup.ReleaseBackdrop();
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        RemovePopup();
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function != EngineKeyFunctions.UIClick || Disabled || IsEditing)
            return;

        if (IsOverReadout(args.RelativePosition.Y))
        {
            ClickReadout();
            args.Handle();
            return;
        }

        BeginPress(args.PointerLocation.Position.Y / UIScale);
        args.Handle();
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);

        if (_showValue)
            DefaultCursorShape = !IsPressed && IsOverReadout(args.RelativePosition.Y) ? CursorShape.Hand : CursorShape.VResize;

        if (IsPressed)
            DragTo(args.GlobalPosition.Y);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        Advance(args.DeltaSeconds);

        UpdatePopup(args.DeltaSeconds);
    }

    /// <summary>
    ///     What a frame does for the popup: shows and places it while the value is moving, then moves its transition on.
    /// </summary>
    public void UpdatePopup(float seconds)
    {
        if (PopupVisible)
            ShowPopup();

        AdvancePopup(seconds);
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        Edit.Measure(Vector2.PositiveInfinity);
        var side = KsTguiKnobMath.BaseSize * _knobSize;
        if (!_showValue)
            return new Vector2(side, side);

        return new Vector2(side, side + ReadoutGap + ReadoutHeight);
    }

    /// <summary>
    ///     The width of the widest number the readout can show, plus a pixel each side, so the text changing never moves
    ///         what is beside it. The control itself stays as wide as the dial.
    /// </summary>
    private float WidestTextWidth()
    {
        var font = TryGetStyleProperty<Font>("font", out var styled) ? styled : UserInterfaceManager.ThemeDefaults.DefaultFont;
        var widest = MathF.Max(MathF.Max(TextWidth(font, MinValue), TextWidth(font, MaxValue)), MathF.Max(TextWidth(font, SettledValue), TextWidth(font, LiveValue)));
        return widest + 2f;
    }

    private float TextWidth(Font font, float value)
    {
        return KsTguiFitText.StringWidth(font, FormatValue(value), UIScale) / UIScale;
    }

    /// <summary>
    ///     The readout's spill past the dial's column takes clicks too, as it is where the number is read. It reads the box from
    ///         the last arrange, as measuring four strings on every mouse move would be dear.
    /// </summary>
    protected override bool HasPoint(Vector2 point)
    {
        return base.HasPoint(point) || _showValue && _arrangedReadoutBox.Contains(point);
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        if (_showValue)
        {
            // The control is only as wide as the dial; the readout spills past it at both sides.
            var readoutBox = ReadoutBox;
            _arrangedReadoutBox = readoutBox;
            _readout.Arrange(readoutBox);
            // The typing box keeps the right edge of the dial's column and grows to the left.
            Edit.Arrange(EditBox(new UIBox2(finalSize.X - readoutBox.Width, readoutBox.Top, finalSize.X, readoutBox.Bottom)));
            return finalSize;
        }

        Edit.Arrange(EditBox(UIBox2.FromDimensions(Vector2.Zero, finalSize)));
        return finalSize;
    }

    /// <summary>
    ///     The typing box: the given box, widened to the left when the number typed in it needs more room. Its text sits at the
    ///         right, so it grows away from the buttons beside a knob rather than into them.
    /// </summary>
    private UIBox2 EditBox(UIBox2 box)
    {
        var font = Edit.TryGetStyleProperty<Font>("font", out var styled) ? styled : UserInterfaceManager.ThemeDefaults.DefaultFont;
        // Both paddings, and a pixel each for the caret after the last character and for rounding.
        var needed = KsTguiFitText.StringWidth(font, Edit.Text, UIScale) / UIScale + 2f * EditPadding + 2f;
        if (needed <= box.Width)
            return box;

        return new UIBox2(box.Right - needed, box.Top, box.Right, box.Bottom);
    }

    /// <summary>
    ///     How much room the typing box has for its text, and how much the text in it needs, in virtual pixels. For tests.
    /// </summary>
    public (float Room, float Needed) EditTextFit
    {
        get
        {
            var font = Edit.TryGetStyleProperty<Font>("font", out var styled) ? styled : UserInterfaceManager.ThemeDefaults.DefaultFont;
            return (Edit.Size.X - 2f * EditPadding, KsTguiFitText.StringWidth(font, Edit.Text, UIScale) / UIScale);
        }
    }

    protected override void StylePropertiesChanged()
    {
        base.StylePropertiesChanged();

        _ring = TryGetStyleProperty<XColor>(KsTguiSheetlet.StylePropertyGaugeRing, out var ring) ? ring : KsTguiPalettes.InputBorder;
        _windowBase = TryGetStyleProperty<XColor>(KsTguiSheetlet.StylePropertyWindowBase, out var windowBase) ? windowBase : KsTguiPalettes.Base;
    }

    // Everything below draws the knob, in device pixels, from the same em the css uses.

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        // The dial is the square at the top; with a readout the control is wider and taller than that.
        var sidePixels = KnobSide * UIScale;
        var vertices = BuildVertices(UIScale, new Vector2(sidePixels, sidePixels), handle.Modulate);
        if (vertices.Count == 0)
            return;

        // The control's own placement is already in the handle's transform; the offset goes in front of it, not over it.
        var oldTransform = handle.GetTransform();
        handle.SetTransform(Matrix3x2.CreateTranslation((PixelSize.X - sidePixels) / 2f, 0f) * oldTransform);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White, vertices.AsSpan());
        handle.SetTransform(oldTransform);
    }

    /// <summary>
    ///     The knob as triangles in device pixels (<see cref="KsTguiKnobDial"/>). Public so that what is drawn can be checked
    ///         without a screen.
    /// </summary>
    public ArraySegment<DrawVertexUV2DColor> BuildVertices(float uiScale, Vector2 pixelSize, XColor modulate)
    {
        var (start, sweep) = FillArc;
        return _dial.Build(new KsTguiKnobDial.Look(uiScale, pixelSize, _knobSize, _windowBase, RingColor, CursorDegrees, start, sweep, modulate));
    }
}
