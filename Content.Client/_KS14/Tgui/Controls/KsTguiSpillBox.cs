using System.Numerics;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     A core with a row under it that may be wider than the core: the box is as wide as the core only, and the
///         <see cref="Spill"/> row is centred under it and spills at both sides. See <see cref="KsTguiSpill"/>.
/// </summary>
public sealed class KsTguiSpillBox : Control
{
    private Control? _core;
    private Control? _spill;

    /// <summary>
    ///     The vertical gap between the core and the spilling row, in virtual pixels.
    /// </summary>
    public float Gap { get; set; }

    /// <summary>
    ///     What sets the box's width.
    /// </summary>
    public Control? Core
    {
        get => _core;
        set => Replace(ref _core, value);
    }

    /// <summary>
    ///     The row under the core, which may be wider than it.
    /// </summary>
    public Control? Spill
    {
        get => _spill;
        set => Replace(ref _spill, value);
    }

    private void Replace(ref Control? slot, Control? value)
    {
        if (slot == value)
            return;

        slot?.Orphan();
        slot = value;
        if (value != null)
            AddChild(value);

        InvalidateMeasure();
    }

    /// <summary>
    ///     The spilling row counts as part of the box, so a click on the part outside the core reaches it.
    /// </summary>
    protected override bool HasPoint(Vector2 point)
    {
        return base.HasPoint(point) || _spill != null && UIBox2.FromDimensions(_spill.Position, _spill.Size).Contains(point);
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        _core?.Measure(Vector2.PositiveInfinity);
        _spill?.Measure(Vector2.PositiveInfinity);
        var core = _core?.DesiredSize ?? Vector2.Zero;
        var spill = _spill?.DesiredSize ?? Vector2.Zero;
        return new Vector2(core.X, core.Y + (_spill == null ? 0f : Gap + spill.Y));
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var core = _core?.DesiredSize ?? Vector2.Zero;
        _core?.Arrange(UIBox2.FromDimensions(Vector2.Zero, core));
        if (_spill != null)
        {
            var (left, width) = KsTguiSpill.Span(core.X, _spill.DesiredSize.X);
            _spill.Arrange(UIBox2.FromDimensions(left, core.Y + Gap, width, _spill.DesiredSize.Y));
        }

        return finalSize;
    }
}
