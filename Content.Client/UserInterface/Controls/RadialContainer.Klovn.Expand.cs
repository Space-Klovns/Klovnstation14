using Robust.Shared.Timing;

namespace Content.Client.UserInterface.Controls;

// Grows from the centre and fades in whenever it is shown, as SS13's radial menus open: a menu opening, or a ring
// opening behind one of its buttons.
public partial class RadialContainer
{
    /// <summary>
    ///     How long it takes to grow to its full radius.
    /// </summary>
    public const float KsExpandSeconds = 0.15f;

    private float _ksExpandElapsed = KsExpandSeconds;

    /// <summary>
    ///     How far it has grown, from 0 just shown to 1 at full radius.
    /// </summary>
    public float KsExpandFactor { get; private set; } = 1f;

    /// <summary>
    ///     Grows it again from the centre.
    /// </summary>
    public void KsRestartExpand()
    {
        _ksExpandElapsed = 0f;
        KsSetExpandFactor(0f);
    }

    /// <summary>
    ///     How far it has grown after <paramref name="elapsed"/> seconds: fast at first, settling at the end.
    /// </summary>
    public static float KsGetExpandFactor(float elapsed)
    {
        var progress = Math.Clamp(elapsed / KsExpandSeconds, 0f, 1f);
        return 1f - MathF.Pow(1f - progress, 3f);
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();

        if (Visible)
            KsRestartExpand();
    }

    protected override void VisibilityChanged(bool newVisible)
    {
        base.VisibilityChanged(newVisible);

        if (newVisible)
            KsRestartExpand();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_ksExpandElapsed >= KsExpandSeconds)
            return;

        _ksExpandElapsed += args.DeltaSeconds;
        KsSetExpandFactor(KsGetExpandFactor(_ksExpandElapsed));
    }

    private void KsSetExpandFactor(float factor)
    {
        KsExpandFactor = factor;
        Modulate = Color.White.WithAlpha(factor);
        InvalidateArrange();
        Parent?.InvalidateArrange();
    }
}
