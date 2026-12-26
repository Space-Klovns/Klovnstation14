using System.Numerics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.UserInterface.Controls;

/// <summary>
///     Shows a share of its contents along one direction, for something that folds out. The contents are laid out whole,
///         from the left or the top, and what is past the share is clipped, so nothing in them moves as they fold.
/// </summary>
public sealed class KsFoldControl : Control
{
    private float _share;

    /// <summary>
    ///     Which way it folds.
    /// </summary>
    public BoxContainer.LayoutOrientation Orientation;

    /// <summary>
    ///     How much of the contents shows, from 0 to 1.
    /// </summary>
    public float Share
    {
        get => _share;
        set
        {
            if (_share == value)
                return;

            _share = value;
            InvalidateMeasure();
        }
    }

    public KsFoldControl()
    {
        RectClipContent = true;
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        var isHorizontal = Orientation == BoxContainer.LayoutOrientation.Horizontal;
        var room = isHorizontal
            ? new Vector2(float.PositiveInfinity, availableSize.Y)
            : new Vector2(availableSize.X, float.PositiveInfinity);

        var size = Vector2.Zero;
        foreach (var child in Children)
        {
            child.Measure(room);
            size = Vector2.Max(size, child.DesiredSize);
        }

        return isHorizontal ? size with { X = size.X * _share } : size with { Y = size.Y * _share };
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var isHorizontal = Orientation == BoxContainer.LayoutOrientation.Horizontal;
        foreach (var child in Children)
        {
            var size = isHorizontal
                ? finalSize with { X = MathF.Max(finalSize.X, child.DesiredSize.X) }
                : finalSize with { Y = MathF.Max(finalSize.Y, child.DesiredSize.Y) };
            child.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
        }

        return finalSize;
    }
}
