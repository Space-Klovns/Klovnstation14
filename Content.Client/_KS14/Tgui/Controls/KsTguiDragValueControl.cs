using System.Globalization;
using Content.Client._KS14.Tgui.Backdrop;
using Content.Shared.Localizations;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using XColor = Robust.Shared.Maths.Color;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     What tgui-core's Knob and Slider share, being the same <c>DraggableControl</c>: a number in a range that is changed by
///         press and drag (<see cref="KsTguiDragValue"/>) or, after a click, by typing, where Enter commits, Escape reverts and
///         losing the focus commits. <see cref="OnChanged"/> is raised when the button is let go. The control itself decides
///         the drag's axis, the layout and the drawing.
/// </summary>
public abstract class KsTguiDragValueControl : KsTguiDragControl
{
    /// <inheritdoc cref="KsTguiDragValue.HoldSeconds"/>
    public const float HoldSeconds = KsTguiDragValue.HoldSeconds;

    /// <inheritdoc cref="KsTguiDragValue.TickSeconds"/>
    public const float TickSeconds = KsTguiDragValue.TickSeconds;

    /// <summary>
    ///     <c>--tooltip-border-radius</c>, and the popup's <c>--space-s</c> and <c>--space-m</c> padding.
    /// </summary>
    protected const float PopupRadius = 4f;

    private const float PopupPaddingVertical = 3f;
    private const float PopupPaddingHorizontal = 6f;

    /// <summary>
    ///     The typing box's padding at each side, <c>--space-m</c>, in virtual pixels.
    /// </summary>
    protected const float EditPadding = 6f;

    private static readonly XColor EditBackground = XColor.FromHex("#0D0D0D");

    private readonly KsTguiDragValue _drag = new();
    private readonly KsTguiStyleBox _editBox = new(EditBackground);
    private readonly KsTguiStyleBox _popupBox = new(KsTguiPalettes.Base, PopupRadius);
    private readonly Label _popupLabel = new() { FontColorOverride = XColor.White };
    private readonly List<(KsTguiColor Color, float Min, float Max)> _ranges = new();

    private float _minValue;
    private float _maxValue = 100f;
    private float _step = 1f;
    private float? _stepPixelSize;
    private string? _unit;
    private Func<float, string>? _format;
    private KsTguiColor? _color;
    private float? _fillValue;
    private bool _disabled;

    /// <summary>
    ///     tgui's <c>onChange</c>, with the value: when the button is let go (after a drag or a click), when a typed value is
    ///         committed, and every <see cref="TickSeconds"/> of a drag when <see cref="TickWhileDragging"/>.
    /// </summary>
    public event Action<float>? OnChanged;

    protected KsTguiDragValueControl()
    {
        MouseFilter = MouseFilterMode.Stop;

        // .NumberInput__input: no border, 0 var(--space-m) of padding. The control adds it, as the order decides what is on top.
        _editBox.SetContentMarginOverride(StyleBox.Margin.Vertical, 0f);
        Edit = new KsTguiRightAlignedLineEdit(_editBox, EditPadding) { Visible = false, SelectAllOnFocus = true };
        Edit.OnTextEntered += _ => Commit();
        Edit.OnFocusExit += _ =>
        {
            if (IsEditing)
                Commit();
        };
        Edit.OnKeyBindDown += args =>
        {
            if (args.Function != EngineKeyFunctions.TextReleaseFocus)
                return;

            Cancel();
            args.Handle();
        };

        _popupBox.SetContentMarginOverride(StyleBox.Margin.Horizontal, PopupPaddingHorizontal);
        _popupBox.SetContentMarginOverride(StyleBox.Margin.Vertical, PopupPaddingVertical);
        Popup = new KsTguiBackdropPanel { PanelOverride = _popupBox, MouseFilter = MouseFilterMode.Ignore, Radius = PopupRadius };
        Popup.AddChild(_popupLabel);
    }

    /// <summary>
    ///     The box a value is typed in, shown while <see cref="IsEditing"/>.
    /// </summary>
    public KsTguiRightAlignedLineEdit Edit { get; }

    /// <summary>
    ///     The box with the live value that shows while dragging. The control places it, in the popup layer.
    /// </summary>
    protected KsTguiBackdropPanel Popup { get; }

    /// <summary>
    ///     The value shown: the one last set, committed or released at, or the live one while dragging.
    /// </summary>
    public float Value
    {
        get => _drag.Shown;
        set => SetValue(value);
    }

    protected float LiveValue => _drag.Live;

    protected float SettledValue => _drag.Settled;

    public float MinValue
    {
        get => _minValue;
        set
        {
            _minValue = value;
            OnLookChanged();
        }
    }

    public float MaxValue
    {
        get => _maxValue;
        set
        {
            _maxValue = value;
            OnLookChanged();
        }
    }

    /// <summary>
    ///     What a drag moves the value by and rounds it to.
    /// </summary>
    public float Step
    {
        get => _step;
        set => _step = value > 0f ? value : 1f;
    }

    /// <summary>
    ///     Pixels of drag for one <see cref="Step"/>. Null is tgui's default: the control's own width over the number of steps,
    ///         which makes dragging that far sweep the whole range.
    /// </summary>
    public float? StepPixelSize
    {
        get => _stepPixelSize;
        set => _stepPixelSize = value is > 0f ? value : null;
    }

    public string? Unit
    {
        get => _unit;
        set
        {
            _unit = value;
            OnTextFormatChanged();
        }
    }

    /// <summary>
    ///     How the value is written, in the control and in the popup. Null writes it as <c>0.##</c>.
    /// </summary>
    public Func<float, string>? Format
    {
        get => _format;
        set
        {
            _format = value;
            OnTextFormatChanged();
        }
    }

    /// <summary>
    ///     tgui's <c>color</c>. Null takes the range the value is in, then the theme's.
    /// </summary>
    public KsTguiColor? Color
    {
        get => _color;
        set
        {
            _color = value;
            OnLookChanged();
        }
    }

    /// <summary>
    ///     The control fills to this instead of the value, while its cursor still shows the value.
    /// </summary>
    public float? FillValue
    {
        get => _fillValue;
        set
        {
            _fillValue = value;
            OnLookChanged();
        }
    }

    public bool Disabled
    {
        get => _disabled;
        set
        {
            _disabled = value;
            OnDisabledChanged();
            if (!value)
                return;

            if (IsEditing)
                Cancel();

            CancelPress();
        }
    }

    /// <summary>
    ///     A typed value may be outside the range. A drag never is.
    /// </summary>
    public bool Unclamped { get; set; }

    public bool TickWhileDragging { get; set; }

    public bool IsEditing { get; private set; }

    /// <summary>
    ///     Pressed, whether or not it has been held long enough to be a drag yet.
    /// </summary>
    public bool IsPressed => _drag.Pressed;

    /// <summary>
    ///     Held long enough to be a drag.
    /// </summary>
    public bool IsDragging => _drag.Dragging;

    /// <summary>
    ///     Whether the press has changed the value yet, which is when tgui re-renders the control and its popup shows.
    /// </summary>
    protected bool Moved => _drag.Moved;

    public string PopupText => FormatValue(LiveValue);

    /// <summary>
    ///     The pixels of drag for a step that the last press used.
    /// </summary>
    public float EffectiveStepPixelSize => _drag.StepPixelSize;

    /// <summary>
    ///     Which way along the screen's axis is more: 1 or -1.
    /// </summary>
    protected abstract float DragSign { get; }

    /// <summary>
    ///     How far a drag sweeps the whole range, for a null <see cref="StepPixelSize"/>.
    /// </summary>
    protected abstract float DragLength { get; }

    /// <summary>
    ///     <see cref="Value"/> may have changed, or whether it is a drag's.
    /// </summary>
    protected abstract void OnShownValueChanged();

    /// <summary>
    ///     How <see cref="FormatValue"/> writes a number changed.
    /// </summary>
    protected abstract void OnTextFormatChanged();

    protected abstract void HidePopup();

    protected virtual void OnPressStarted()
    {
    }

    /// <summary>
    ///     The range, a colour or the fill changed.
    /// </summary>
    protected virtual void OnLookChanged()
    {
    }

    protected virtual void OnDisabledChanged()
    {
    }

    protected virtual void OnEditingChanged()
    {
    }

    /// <summary>
    ///     Colours a stretch of the control, in its own values, for when no <see cref="Color"/> is set.
    /// </summary>
    public void AddRange(KsTguiColor color, float min, float max)
    {
        _ranges.Add((color, min, max));
        OnLookChanged();
    }

    public void ClearRanges()
    {
        _ranges.Clear();
        OnLookChanged();
    }

    /// <summary>
    ///     The colour of the first range that holds a value, both ends included, as tgui's <c>keyOfMatchingRange</c>; null when
    ///         none does.
    /// </summary>
    protected KsTguiColor? RangeColor(float value)
    {
        foreach (var (color, min, max) in _ranges)
        {
            if (value >= min && value <= max)
                return color;
        }

        return null;
    }

    /// <summary>
    ///     Shows a number from outside. While the player is dragging, theirs stays.
    /// </summary>
    public virtual void SetValue(float value)
    {
        _drag.Set(value);
        OnShownValueChanged();
    }

    /// <summary>
    ///     A press on the control. <paramref name="pointer"/> is where the pointer is along the drag's axis.
    /// </summary>
    public void BeginPress(float pointer)
    {
        if (Disabled || IsEditing)
            return;

        _drag.Press(pointer, StepPixelSize ?? KsTguiKnobMath.DefaultStepPixelSize(DragLength, MinValue, MaxValue, Step));
        OnPressStarted();
    }

    /// <inheritdoc cref="KsTguiDragValue.DragTo"/>
    public void DragTo(float pointer)
    {
        if (_drag.DragTo(pointer, DragSign, Step, MinValue, MaxValue))
            OnShownValueChanged();
    }

    /// <summary>
    ///     The button was let go. As in tgui this is <see cref="OnChanged"/> every time, with the value the drag reached, or
    ///         the one it started on if it did not move. A click also starts editing, once the hold would have been up.
    /// </summary>
    public void Release()
    {
        if (!IsPressed)
            return;

        _drag.Release();
        var released = SettledValue;
        HidePopup();
        OnShownValueChanged();

        OnChanged?.Invoke(released);
    }

    /// <summary>
    ///     Time passing: the hold that makes a press a drag or a click, and the tick of <see cref="TickWhileDragging"/>.
    /// </summary>
    public void Advance(float seconds)
    {
        var clicked = _drag.Advance(seconds, out var ticks);
        for (var i = 0; i < ticks && TickWhileDragging; i++)
            OnChanged?.Invoke(LiveValue);

        if (clicked && !Disabled)
            BeginEditing();
    }

    /// <summary>
    ///     Commits what is in the box, as Enter or losing focus does: held to the range unless <see cref="Unclamped"/>, and a
    ///         non-number cancels.
    /// </summary>
    public void Commit()
    {
        if (!IsEditing)
            return;

        EndEditing();

        if (!UserInputParser.TryFloat(Edit.Text, out var parsed))
            return;

        if (KsTguiKnobMath.TypedValue(parsed, MinValue, MaxValue, Unclamped) is not { } typed)
            return;

        _drag.Set(typed);
        OnShownValueChanged();
        OnChanged?.Invoke(typed);
    }

    /// <summary>
    ///     Escape: stops editing and keeps the value there was.
    /// </summary>
    public void Cancel()
    {
        EndEditing();
    }

    protected override void CancelPress()
    {
        _drag.Cancel();
        HidePopup();
        OnShownValueChanged();
    }

    /// <summary>
    ///     Opens the typing box with everything selected. Nothing is reported until it is committed.
    /// </summary>
    protected void BeginEditing()
    {
        IsEditing = true;
        Edit.OpenWith(LiveValue.ToString(CultureInfo.CurrentCulture));
        OnEditingChanged();
        InvalidateArrange();
    }

    private void EndEditing()
    {
        if (!IsEditing)
            return;

        IsEditing = false;
        OnEditingChanged();
        Edit.Close();
    }

    protected string FormatValue(float value)
    {
        var text = _format != null ? _format(value) : value.ToString("0.##", CultureInfo.CurrentCulture);
        return string.IsNullOrEmpty(_unit) ? text : text + " " + _unit;
    }

    protected void RefreshPopupText()
    {
        _popupLabel.Text = PopupText;
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);

        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        Release();
        args.Handle();
    }

    protected override void StylePropertiesChanged()
    {
        base.StylePropertiesChanged();

        _editBox.BackgroundColor = TryGetStyleProperty<XColor>(KsTguiSheetlet.StylePropertyInputBackground, out var background) ? background : EditBackground;
        _popupBox.BackgroundColor = TryGetStyleProperty<XColor>(KsTguiSheetlet.StylePropertyTooltip, out var tooltip) ? tooltip : KsTguiPalettes.Base;
        _popupBox.Tint = TryGetStyleProperty<KsTguiTint>(KsTguiSheetlet.StylePropertyTooltipTint, out var tooltipTint) ? tooltipTint : null;
    }
}
