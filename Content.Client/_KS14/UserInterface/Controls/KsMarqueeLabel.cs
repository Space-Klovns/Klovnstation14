using System.Numerics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._KS14.UserInterface.Controls;

/// <summary>
///     One line of text that scrolls when it is wider than the room it is given: it rests on its start, moves along until
///         its end can be read, rests there as long, moves back, and starts again. Text that fits stays still. Like a
///         clipped label, it asks for its height but no width, so give it one (<see cref="Control.HorizontalExpand"/>, or
///         a <see cref="Control.MinWidth"/>). The text itself is styled through <see cref="Label"/>.
/// </summary>
public sealed class KsMarqueeLabel : Control
{
    /// <summary>
    ///     How long the text rests at each end.
    /// </summary>
    public static readonly TimeSpan RestTime = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How fast the text moves, in virtual pixels a second.
    /// </summary>
    public const float ScrollSpeed = 40f;

    private TimeSpan _elapsed;
    private float _offset;

    public Label Label { get; } = new();

    /// <summary>
    ///     How much of the text, in virtual pixels, is hidden to the left.
    /// </summary>
    public float Offset => _offset;

    /// <summary>
    ///     How much wider the text is than its room; 0 when it fits.
    /// </summary>
    public float Overflow => MathF.Max(0f, Label.DesiredSize.X - Size.X);

    public KsMarqueeLabel()
    {
        RectClipContent = true;
        AddChild(Label);
    }

    /// <summary>
    ///     Puts the text back at its start, resting.
    /// </summary>
    public void Restart()
    {
        _elapsed = TimeSpan.Zero;
        UpdateOffset();
    }

    /// <summary>
    ///     How far along the text is after <paramref name="elapsed"/>, for text that is <paramref name="overflow"/> wider
    ///         than its room.
    /// </summary>
    public static float GetOffset(TimeSpan elapsed, float overflow)
    {
        if (overflow <= 0f)
            return 0f;

        var restSeconds = RestTime.TotalSeconds;
        var moveSeconds = (double)(overflow / ScrollSpeed);
        var phase = elapsed.TotalSeconds % (2 * (restSeconds + moveSeconds));

        // The way back is the way there, run backwards from the end.
        var isReturning = phase >= restSeconds + moveSeconds;
        if (isReturning)
            phase -= restSeconds + moveSeconds;

        var progress = (float)Math.Clamp((phase - restSeconds) / moveSeconds, 0, 1);
        return overflow * (isReturning ? 1f - progress : progress);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        _elapsed += TimeSpan.FromSeconds(args.DeltaSeconds);
        UpdateOffset();
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        Label.Measure(Vector2Helpers.Infinity);
        return new Vector2(0f, Label.DesiredSize.Y);
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var width = MathF.Max(finalSize.X, Label.DesiredSize.X);
        Label.Arrange(UIBox2.FromDimensions(new Vector2(-_offset, 0f), new Vector2(width, finalSize.Y)));
        return finalSize;
    }

    private void UpdateOffset()
    {
        var offset = GetOffset(_elapsed, Overflow);
        if (MathHelper.CloseTo(offset, _offset))
            return;

        _offset = offset;
        InvalidateArrange();
    }
}
