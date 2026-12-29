namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     How far a row that is wider than its strip is scrolled, and where it is scrolling to, both held to what there is.
/// </summary>
public sealed class KsTguiTabScroll
{
    private float _viewportWidth;

    /// <summary>
    ///     The width of the whole row.
    /// </summary>
    public float ContentWidth { get; set; }

    public float Offset { get; private set; }

    public float Target { get; private set; }

    private float Max => MathF.Max(0f, ContentWidth - _viewportWidth);

    /// <summary>
    ///     Whether the strip has been laid out and is too narrow for the row.
    /// </summary>
    public bool CanScroll => _viewportWidth > 0f && ContentWidth > _viewportWidth;

    public bool MoreLeft => Offset > 0.01f;

    public bool MoreRight => Offset + _viewportWidth < ContentWidth - 0.5f;

    public void Reset()
    {
        Offset = 0f;
        Target = 0f;
    }

    /// <summary>
    ///     Takes the strip's width, scrolling back if that leaves the row past its end.
    /// </summary>
    public void SetViewport(float width)
    {
        _viewportWidth = width;
        Offset = Math.Clamp(Offset, 0f, Max);
        Target = Math.Clamp(Target, 0f, Max);
    }

    /// <summary>
    ///     Scrolls this far at once.
    /// </summary>
    public void By(float distance)
    {
        Offset = Math.Clamp(Offset + distance, 0f, Max);
        Target = Offset;
    }

    /// <summary>
    ///     tgui's scroll buttons: <c>scrollBy</c> half the visible width, smoothly.
    /// </summary>
    public void ByHalf(float direction)
    {
        Target = Math.Clamp(Offset + direction * 0.5f * _viewportWidth, 0f, Max);
    }

    /// <summary>
    ///     Brings this place in the row to the middle of the strip.
    /// </summary>
    public void CentreOn(float centre, bool smooth)
    {
        Target = Math.Clamp(centre - _viewportWidth / 2f, 0f, Max);
        if (!smooth)
            Offset = Target;
    }

    /// <summary>
    ///     Moves towards the target, an ease-out as a browser's smooth scroll. False when it is already there.
    /// </summary>
    public bool Advance(float seconds)
    {
        var difference = Target - Offset;
        if (difference == 0f)
            return false;

        Offset = MathF.Abs(difference) < 0.5f ? Target : Offset + difference * (1f - MathF.Exp(-15f * seconds));
        return true;
    }
}
