namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     tgui-core's <c>DraggableControl</c> without a control: a settled value, and a press that drags a live one away from it.
///         A press only drags once it has been held for <see cref="HoldSeconds"/>; let go sooner it is a click.
/// </summary>
public sealed class KsTguiDragValue
{
    /// <summary>
    ///     How long a press must be held before it is a drag, and a release sooner than this is a click
    ///         (<c>DraggableControl</c>'s 100 ms timeout).
    /// </summary>
    public const float HoldSeconds = 0.1f;

    /// <summary>
    ///     <c>updateRate</c>, the interval of the ticks of a drag.
    /// </summary>
    public const float TickSeconds = 0.4f;

    private bool _holdPassed;
    private bool _pendingClick;
    private float _held;
    private float _tickElapsed;
    private float _origin;
    private float _original;

    /// <summary>
    ///     The value last set, or released at.
    /// </summary>
    public float Settled { get; private set; }

    /// <summary>
    ///     The value the drag has reached; the settled one when there is none.
    /// </summary>
    public float Live { get; private set; }

    public float Shown => Pressed ? Live : Settled;

    public bool Pressed { get; private set; }

    public bool Dragging => Pressed && _holdPassed;

    /// <summary>
    ///     Whether this press has changed the value yet.
    /// </summary>
    public bool Moved { get; private set; }

    /// <summary>
    ///     The pixels of drag for a step that the last press used.
    /// </summary>
    public float StepPixelSize { get; private set; } = 1f;

    /// <summary>
    ///     Settles on a value from outside. A drag in progress keeps its own.
    /// </summary>
    public void Set(float value)
    {
        Settled = value;
        if (!Pressed)
            Live = value;
    }

    /// <param name="origin">Where the pointer is, along the drag's axis.</param>
    /// <param name="stepPixelSize">The pixels of drag for a step.</param>
    public void Press(float origin, float stepPixelSize)
    {
        StepPixelSize = stepPixelSize;
        Pressed = true;
        _holdPassed = false;
        _pendingClick = false;
        Moved = false;
        _held = 0f;
        _tickElapsed = 0f;
        _origin = origin;
        _original = Settled;
        Live = Settled;
    }

    /// <summary>
    ///     The pointer moved. Only counts once the press is a drag, as DraggableControl only listens for moves from then; the
    ///         distance is still from where it was pressed.
    /// </summary>
    /// <param name="sign">Which way along the axis is more.</param>
    /// <returns>Whether it counted.</returns>
    public bool DragTo(float pointer, float sign, float step, float minimum, float maximum)
    {
        if (!Dragging)
            return false;

        var value = KsTguiKnobMath.DragValue(_original, (pointer - _origin) * sign, step, StepPixelSize, minimum, maximum);
        if (value != Live)
            Moved = true;

        Live = value;
        return true;
    }

    /// <summary>
    ///     Ends the press where the drag got to. Too soon for a drag it is a click, which <see cref="Advance"/> reports once
    ///         the hold would have been up.
    /// </summary>
    public void Release()
    {
        Pressed = false;
        Moved = false;
        Settled = Live;
        _pendingClick = !_holdPassed;
    }

    /// <summary>
    ///     Forgets the press and goes back to the settled value.
    /// </summary>
    public void Cancel()
    {
        Pressed = false;
        _holdPassed = false;
        _pendingClick = false;
        Moved = false;
        Live = Settled;
    }

    /// <summary>
    ///     Moves the hold and tick timers on.
    /// </summary>
    /// <param name="ticks">How many <see cref="TickSeconds"/> of the drag have gone by.</param>
    /// <returns>Whether a click has just come due.</returns>
    public bool Advance(float seconds, out int ticks)
    {
        ticks = 0;
        if (Dragging)
        {
            _tickElapsed += seconds;
            while (_tickElapsed >= TickSeconds)
            {
                _tickElapsed -= TickSeconds;
                ticks++;
            }

            return false;
        }

        if (!Pressed && !_pendingClick)
            return false;

        _held += seconds;
        if (_held < HoldSeconds)
            return false;

        if (Pressed)
        {
            _holdPassed = true;
            return false;
        }

        _pendingClick = false;
        return true;
    }
}
